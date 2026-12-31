using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;

using MassTransit;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Terminals;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.ServiceDefaults;
using TaskFlow.Worker.Diagnostics;

namespace TaskFlow.IntegrationTests.Terminals;

[Collection(InfraCollectionDefinition.Name)]
public sealed class TerminalWorkerTests(InfraFixture infra) : IAsyncLifetime
{
  private const string CoordinatorQueue = $"{TerminalQueues.Prefix}test-coordinator";

  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private readonly ConcurrentQueue<object> _messages = new();
  private TerminalWorker? _worker;
  private IBusControl? _bus;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private IBusControl Bus => _bus!;

  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  public async ValueTask DisposeAsync()
  {
    if (_worker is not null)
    {
      await _worker.DisposeAsync();
    }
    if (_bus is not null)
    {
      await _bus.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task SilentCoordinator_LosesItsShell_AndTheCommandGoesOn()
  {
    await StartAsync(enabled: true, silenceTimeout: "00:00:02");
    var jobId = await RunJobAsync("until pgrep -f 'sleep 30[0]'; do sleep 0.1; done; while pgrep -f 'sleep 30[0]'; do sleep 0.1; done");

    await OpenAsync(jobId);
    var ready = await WaitForAsync<TerminalReady>();
    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, 0, "sleep 300\r"u8.ToArray()));

    var finished = await WaitForAsync<JobFinished>();
    Assert.Equal(JobResult.Succeeded, finished.Result);
    Assert.Contains(_messages, message => message is TerminalKeepAlive);
    Assert.DoesNotContain(_messages, message => message is TerminalClosed);
  }

  [Fact]
  public async Task UnacknowledgedOutput_StopsAtTheWindow_AndGoesOnAfterAnAck()
  {
    await StartAsync(enabled: true);
    var jobId = await RunJobAsync("exec sleep 60");
    using var sessions = new MetricCollector<long>(
      _worker!.Host.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.TerminalsName);
    await OpenAsync(jobId);
    var ready = await WaitForAsync<TerminalReady>();
    Assert.Equal([1], sessions.GetMeasurementSnapshot().Select(measurement => measurement.Value));

    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, 0, "yes\r"u8.ToArray()));
    await WaitUntilAsync(() => OutputBytes() > TerminalLimits.OutputWindowBytes - TerminalLimits.MaxChunkBytes);
    await Task.Delay(TimeSpan.FromSeconds(1), Ct);
    var stopped = OutputBytes();
    await SendAsync(ready.Input, new TerminalAck(ready.SessionId, stopped));
    await WaitUntilAsync(() => OutputBytes() > stopped);

    Assert.InRange(stopped, 1, TerminalLimits.OutputWindowBytes);
    long expected = 0;
    foreach (var output in _messages.OfType<TerminalOutput>())
    {
      Assert.Equal(expected, output.Offset);
      expected += output.Data.Length;
    }
    await SendAsync(ready.Input, new TerminalClosed(ready.SessionId, TerminalCloseReason.ClientClosed));
    Assert.Equal(TerminalCloseReason.ClientClosed, (await WaitForAsync<TerminalClosed>()).Reason);
    Assert.Equal([1, -1], sessions.GetMeasurementSnapshot().Select(measurement => measurement.Value));
    await Bus.Publish(new CancelJob(jobId), Ct);
    await WaitForAsync<JobFinished>();
  }

  [Fact]
  public async Task Traces_HaveTheOpening_AndNoBytes()
  {
    using var spans = new TerminalSpans();
    await StartAsync(enabled: true);
    var jobId = await RunJobAsync("exec sleep 60");
    using (var parent = new Activity("open").SetIdFormat(ActivityIdFormat.W3C))
    {
      parent.ActivityTraceFlags = ActivityTraceFlags.Recorded;
      parent.Start();
      await OpenAsync(jobId);
    }
    var ready = await WaitForAsync<TerminalReady>();
    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, 0, "echo o''ne; exit\r"u8.ToArray()));
    await WaitForAsync<TerminalClosed>();
    await Bus.Publish(new CancelJob(jobId), Ct);
    await WaitForAsync<JobFinished>();

    var opening = await spans.SentAsync<OpenTerminal>(Ct);
    var opened = await spans.SentAsync<AttemptTerminalOpened>(Ct);
    Assert.Equal(opening.TraceId, opened.TraceId);
    Assert.Contains("one\r\n", OutputText());
    Assert.Empty(spans.OfSessionMessages);
  }

  [Fact]
  public async Task LostInput_ClosesTheSession_AndARepeatedPartIsIgnored()
  {
    await StartAsync(enabled: true);
    var jobId = await RunJobAsync("exec sleep 60");
    await OpenAsync(jobId);
    var ready = await WaitForAsync<TerminalReady>();
    var first = "echo o''ne\r"u8.ToArray();

    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, 0, first));
    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, 0, first));
    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, first.Length, "echo t''wo\r"u8.ToArray()));
    await WaitUntilAsync(() => OutputText().Contains("two\r\n", StringComparison.Ordinal));
    await SendAsync(ready.Input, new TerminalInput(ready.SessionId, 1_000, first));

    Assert.Equal(TerminalCloseReason.Failed, (await WaitForAsync<TerminalClosed>()).Reason);
    Assert.Single(OutputText().Split("one\r\n").Skip(1));
    await Bus.Publish(new CancelJob(jobId), Ct);
    await WaitForAsync<JobFinished>();
  }

  [Fact]
  public async Task DisabledWorker_AndAWorkerWithoutTheAttempt_DoNotAnswer()
  {
    await StartAsync(enabled: false);
    var jobId = await RunJobAsync("sleep 2");

    await OpenAsync(jobId);
    await OpenAsync(Guid.CreateVersion7());
    await WaitForAsync<JobFinished>();

    Assert.DoesNotContain(_messages, message => message is TerminalReady or TerminalClosed or AttemptTerminalOpened);
  }

  private async Task StartAsync(bool enabled, string silenceTimeout = "00:00:30")
  {
    _worker = await TerminalWorker.StartAsync(
      infra,
      InfraFixture.RootVHost,
      new Dictionary<string, string?>
      {
        ["Terminal:Enabled"] = enabled.ToString(),
        ["Terminal:SilenceTimeout"] = silenceTimeout,
        ["Terminal:KeepAliveInterval"] = "00:00:00.500",
      },
      Ct);
    _bus = infra.CreateBus(cfg => cfg.ReceiveEndpoint(CoordinatorQueue, endpoint =>
    {
      endpoint.AutoDelete = true;
      endpoint.Durable = false;
      endpoint.PrefetchCount = 1;
      endpoint.ConcurrentMessageLimit = 1;
      Collect<JobStarted>(endpoint);
      Collect<JobFinished>(endpoint);
      Collect<AttemptTerminalOpened>(endpoint);
      Collect<TerminalReady>(endpoint);
      Collect<TerminalOutput>(endpoint);
      Collect<TerminalKeepAlive>(endpoint);
      Collect<TerminalClosed>(endpoint);
    }));
    await _bus.StartAsync(Ct);
  }

  private void Collect<T>(IReceiveEndpointConfigurator endpoint) where T : class =>
    endpoint.Handler<T>(context =>
    {
      _messages.Enqueue(context.Message);
      return Task.CompletedTask;
    });

  private async Task<Guid> RunJobAsync(string command)
  {
    var jobId = Guid.CreateVersion7();
    await infra.SendRunJobAsync(new RunJob(jobId, 1, command, TimeoutSeconds: 60), Ct);
    await WaitForAsync<JobStarted>();
    await Task.Delay(TimeSpan.FromMilliseconds(300), Ct);
    return jobId;
  }

  private Task OpenAsync(Guid jobId) =>
    Bus.Publish(
      new OpenTerminal(
        Guid.CreateVersion7(), jobId, 1, 80, 24, new Uri(Bus.Address, $"{CoordinatorQueue}?temporary=true")), Ct);

  private async Task SendAsync<T>(Uri input, T message) where T : class =>
    await (await Bus.GetSendEndpoint(input)).Send(message, Ct);

  private long OutputBytes() => _messages.OfType<TerminalOutput>().Sum(output => (long)output.Data.Length);

  private string OutputText() => Encoding.UTF8.GetString([.. _messages.OfType<TerminalOutput>().SelectMany(output => output.Data)]);

  private async Task<T> WaitForAsync<T>()
  {
    await WaitUntilAsync(() => _messages.OfType<T>().Any());
    return _messages.OfType<T>().First();
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);
    while (!condition())
    {
      await Task.Delay(20, timeout.Token);
    }
  }
}
