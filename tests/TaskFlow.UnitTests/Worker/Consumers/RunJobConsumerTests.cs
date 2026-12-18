using System.Diagnostics.Metrics;

using MassTransit;
using MassTransit.Context;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Messaging;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.UnitTests.Worker.Consumers;

public sealed class RunJobConsumerTests
{
  private const string WorkerId = "worker-1";
  private const string Command = "echo hello";
  private const int TimeoutSeconds = 30;
  private const int Attempt = 3;

  private static readonly TimeSpan RunDuration = TimeSpan.FromSeconds(7);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Publishes_JobStarted_then_JobFinished_for_the_same_attempt_and_worker()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out var time);
    using var attemptsLost = AttemptsLostCollector(provider);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var startedAt = time.GetUtcNow();
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var started = Assert.Single(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));

    Assert.Equal(new JobStarted(jobId, Attempt, WorkerId, startedAt), started);
    Assert.Equal(
      new JobFinished(jobId, Attempt, WorkerId, JobResult.Succeeded, ExitCode: 0, Error: null, startedAt + RunDuration),
      finished);

    Assert.True(runner.JobStartedPublishedBeforeRun, "JobStarted must be published before the process starts.");
    Assert.Empty(attemptsLost.GetMeasurementSnapshot());
  }

  [Fact]
  public async Task Passes_RunJob_to_the_runner()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var request = Assert.Single(runner.Requests);
    Assert.Equal(new ProcessRunRequest(jobId, Attempt, Command, TimeSpan.FromSeconds(TimeoutSeconds)), request);
  }

  [Theory]
  [InlineData(JobResult.Failed, 2, null)]
  [InlineData(JobResult.TimedOut, null, "Timed out after 00:00:30.")]
  [InlineData(JobResult.Failed, null, "Cannot start '/bin/sh': No such file or directory")]
  public async Task Reports_the_runner_result_in_JobFinished(JobResult result, int? exitCode, string? error)
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(result, exitCode, error));
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(result, finished.Result);
    Assert.Equal(exitCode, finished.ExitCode);
    Assert.Equal(error, finished.Error);
  }

  [Fact]
  public async Task Redelivered_RunJob_is_reported_as_AttemptLost_and_not_executed()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _, redelivered: true);
    using var attemptsLost = AttemptsLostCollector(provider);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var lost = Assert.Single(Published<AttemptLost>(harness));
    Assert.Equal(new AttemptLost(jobId, Attempt, WorkerId), lost);
    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
    Assert.Equal(1, Assert.Single(attemptsLost.GetMeasurementSnapshot()).Value);
  }

  [Fact]
  public async Task Job_stopped_by_the_shutdown_deadline_is_reported_as_worker_shutdown()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out var time, lifetime: lifetime);
    var harness = await provider.StartTestHarness();
    _ = provider.GetRequiredService<WorkerShutdownSignal>();
    lifetime.StopApplication();
    time.Advance(provider.GetRequiredService<IOptions<WorkerShutdownOptions>>().Value.ShutdownJobWait);

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.True(Assert.Single(runner.Tokens).IsCancellationRequested);
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Failed, finished.Result);
    Assert.Equal(RunJobConsumer.WorkerShutdownError, finished.Error);
  }

  [Fact]
  public async Task Canceled_result_without_shutdown_is_not_reported_as_worker_shutdown()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out _, lifetime: lifetime);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Canceled, finished.Result);
    Assert.Equal("Canceled.", finished.Error);
  }

  [Fact]
  public async Task Host_stopping_alone_does_not_cancel_the_running_job()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out _, lifetime: lifetime);
    var harness = await provider.StartTestHarness();
    lifetime.StopApplication();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.False(Assert.Single(runner.Tokens).IsCancellationRequested);
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
  }

  [Fact]
  public async Task Lost_connection_kills_the_attempt_and_publishes_no_JobFinished()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."));
    var watcher = new FakeConnectionWatcher();
    runner.OnRun = () => watcher.Fence!.Trip();
    await using var provider = BuildProvider(runner, out _, watcher: watcher);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.True(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.False(Assert.Single(runner.Tokens).IsCancellationRequested);
    Assert.Single(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
  }

  [Fact]
  public async Task Healthy_connection_does_not_kill_the_attempt()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    var watcher = new FakeConnectionWatcher();
    await using var provider = BuildProvider(runner, out _, watcher: watcher);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.False(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
  }

  [Fact]
  public async Task Cancel_during_the_run_stops_the_process_politely_and_reports_canceled()
  {
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var runner = new ScriptedProcessRunner(async (_, ct, _) =>
    {
      started.SetResult();
      await Task.Delay(Timeout.InfiniteTimeSpan, ct).ContinueWith(_ => { }, TaskScheduler.Default);
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
    });
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();
    var runJobId = NewId.NextGuid();

    await harness.Bus.Publish(new RunJob(jobId, Attempt, Command, TimeoutSeconds), ctx => ctx.MessageId = runJobId, Ct);
    await started.Task.WaitAsync(Ct);
    await harness.Bus.Publish(new CancelJob(jobId), Ct);
    Assert.True(await harness.GetConsumerHarness<RunJobConsumer>().Consumed.Any<RunJob>(x => x.Context.MessageId == runJobId, Ct));

    Assert.True(Assert.Single(runner.Tokens).IsCancellationRequested);
    Assert.False(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.Single(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Canceled, finished.Result);
    Assert.Equal(jobId, finished.JobId);
    Assert.Null(provider.GetRequiredService<JobCancellationRegistry>().RunningJobId);
  }

  [Fact]
  public async Task RunJob_for_a_job_canceled_before_start_is_reported_canceled_and_not_executed()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out var time);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();
    var cancelId = NewId.NextGuid();

    await harness.Bus.Publish(new CancelJob(jobId), ctx => ctx.MessageId = cancelId, Ct);
    Assert.True(await harness.GetConsumerHarness<CancelJobConsumer>().Consumed.Any<CancelJob>(x => x.Context.MessageId == cancelId, Ct));
    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(
      new JobFinished(jobId, Attempt, WorkerId, JobResult.Canceled, ExitCode: null, RunJobConsumer.CanceledBeforeStartError, time.GetUtcNow()),
      finished);
  }

  public enum CoincidingStop
  {
    Shutdown,
    Timeout,
    ProcessExited,
    LostConnection,
  }

  [Theory]
  [InlineData(CoincidingStop.Shutdown, JobResult.Canceled, "Canceled.")]
  [InlineData(CoincidingStop.Timeout, JobResult.TimedOut, "Timed out after 00:00:30.")]
  [InlineData(CoincidingStop.ProcessExited, JobResult.Succeeded, null)]
  [InlineData(CoincidingStop.LostConnection, null, null)]
  public async Task Cancel_together_with_another_stop_reason_is_reported_by_priority(
    CoincidingStop other, JobResult? expectedResult, string? expectedError)
  {
    using var lifetime = new FakeHostApplicationLifetime();
    var watcher = new FakeConnectionWatcher();
    JobCancellationRegistry? registry = null;
    var runner = new ScriptedProcessRunner(async (request, _, _) =>
    {
      await registry!.CancelAsync(request.JobId);
      return other switch
      {
        CoincidingStop.Shutdown => new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled."),
        CoincidingStop.Timeout => new ProcessRunResult(JobResult.TimedOut, ExitCode: null, "Timed out after 00:00:30."),
        CoincidingStop.ProcessExited => new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null),
        CoincidingStop.LostConnection => Trip(watcher),
        _ => throw new ArgumentOutOfRangeException(nameof(other), other, null),
      };
    });
    await using var provider = BuildProvider(runner, out var time, lifetime: lifetime, watcher: watcher);
    registry = provider.GetRequiredService<JobCancellationRegistry>();
    var harness = await provider.StartTestHarness();
    if (other == CoincidingStop.Shutdown)
    {
      _ = provider.GetRequiredService<WorkerShutdownSignal>();
      lifetime.StopApplication();
      time.Advance(provider.GetRequiredService<IOptions<WorkerShutdownOptions>>().Value.ShutdownJobWait);
    }

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    var finished = Published<JobFinished>(harness);
    if (expectedResult is null)
    {
      Assert.Empty(finished);
      return;
    }
    var single = Assert.Single(finished);
    Assert.Equal(expectedResult, single.Result);
    Assert.Equal(expectedError, single.Error);

    static ProcessRunResult Trip(FakeConnectionWatcher watcher)
    {
      watcher.Fence!.Trip();
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
    }
  }

  private static MetricCollector<long> AttemptsLostCollector(IServiceProvider provider) =>
    new(provider.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.AttemptsLostName);

  private static ServiceProvider BuildProvider(IProcessRunner runner, out FakeTimeProvider time, bool redelivered = false, IHostApplicationLifetime? lifetime = null, IConnectionWatcher? watcher = null)
  {
    time = new FakeTimeProvider();
    if (runner is FakeProcessRunner fake)
    {
      fake.Time = time;
    }
    return new ServiceCollection()
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.AddConsumer<RunJobConsumer, RunJobConsumerDefinition>(c =>
        {
          if (redelivered)
          {
            c.Message<RunJob>(m => m.UseFilter(new SimulateRedeliveryFilter()));
          }
        });
        cfg.AddConsumer<CancelJobConsumer, CancelJobConsumerDefinition>();
      })
      .AddSingleton<IProcessRunner>(runner)
      .AddSingleton<IOutputSink>(new CollectingOutputSink())
      .AddSingleton(new WorkerIdentity(WorkerId))
      .AddMetrics()
      .AddSingleton<WorkerMetrics>()
      .AddSingleton(lifetime ?? new FakeHostApplicationLifetime())
      .AddSingleton<WorkerShutdownSignal>()
      .AddSingleton(watcher ?? new ConnectionWatcher())
      .AddOptions()
      .AddSingleton<TimeProvider>(time)
      .AddSingleton<JobCancellationRegistry>()
      .BuildServiceProvider(validateScopes: true);
  }

  private static async Task ConsumeAsync(ITestHarness harness, RunJob message)
  {
    var messageId = NewId.NextGuid();
    await harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);

    var consumer = harness.GetConsumerHarness<RunJobConsumer>();
    Assert.True(await consumer.Consumed.Any<RunJob>(x => x.Context.MessageId == messageId, Ct));
  }

  private static List<T> Published<T>(ITestHarness harness)
    where T : class =>
    [.. harness.Published.Select<T>(Ct).Select(x => x.Context.Message)];

  private sealed class FakeProcessRunner(ProcessRunResult result) : IProcessRunner
  {
    private readonly List<ProcessRunRequest> _requests = [];

    public ITestHarness? Harness { get; set; }

    public FakeTimeProvider? Time { get; set; }

    public IReadOnlyList<ProcessRunRequest> Requests => _requests;

    public List<CancellationToken> Tokens { get; } = [];

    public List<CancellationToken> Kills { get; } = [];

    public Action? OnRun { get; set; }

    public bool JobStartedPublishedBeforeRun { get; private set; }

    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      _requests.Add(request);
      Tokens.Add(ct);
      Kills.Add(kill);
      OnRun?.Invoke();
      JobStartedPublishedBeforeRun = Harness?.Published.Select<JobStarted>(ct).Any() ?? false;
      Time?.Advance(RunDuration);
      return Task.FromResult(result);
    }
  }

  private sealed class ScriptedProcessRunner(
    Func<ProcessRunRequest, CancellationToken, CancellationToken, Task<ProcessRunResult>> script) : IProcessRunner
  {
    public List<CancellationToken> Tokens { get; } = [];

    public List<CancellationToken> Kills { get; } = [];

    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      Tokens.Add(ct);
      Kills.Add(kill);
      return script(request, ct, kill);
    }
  }

  private sealed class SimulateRedeliveryFilter : IFilter<ConsumeContext<RunJob>>
  {
    public Task Send(ConsumeContext<RunJob> context, IPipe<ConsumeContext<RunJob>> next) =>
      next.Send(new RedeliveredConsumeContext(context));

    public void Probe(ProbeContext context) => context.CreateFilterScope("simulateRedelivery");
  }

  private sealed class RedeliveredConsumeContext(ConsumeContext<RunJob> context)
    : ConsumeContextProxy<RunJob>(context), ConsumeContext<RunJob>
  {
    private readonly ReceiveContext _receiveContext = new RedeliveredReceiveContext(context.ReceiveContext);

    ReceiveContext ConsumeContext.ReceiveContext => _receiveContext;
  }

  private sealed class RedeliveredReceiveContext(ReceiveContext context) : ReceiveContextProxy(context), ReceiveContext
  {
    bool ReceiveContext.Redelivered => true;
  }

  private sealed class FakeConnectionWatcher : IConnectionWatcher
  {
    public ConnectionFence? Fence { get; private set; }

    public ConnectionFence Watch(ReceiveContext delivery) => Fence = new ConnectionFence(channel: null);
  }
}
