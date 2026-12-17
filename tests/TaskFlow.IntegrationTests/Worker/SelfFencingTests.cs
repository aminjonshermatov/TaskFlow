using System.Globalization;
using System.Net.Http.Json;

using DotNet.Testcontainers.Builders;

using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Worker.Execution;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class SelfFencingTests(InfraFixture infra)
{
  private const int HeartbeatSeconds = 5;
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(60);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task SilentConnectionLoss_KillsTheAttemptImmediately_AndPublishesNoJobFinished()
  {
    var jobId = Guid.CreateVersion7();
    await infra.PrepareRunJobQueueAsync(Ct);

    await using var toxiproxy = new ContainerBuilder(Constants.Toxiproxy.DockerImage)
      .WithPortBinding(Constants.Toxiproxy.ApiPort, assignRandomHostPort: true)
      .WithPortBinding(Constants.Toxiproxy.ProxyPort, assignRandomHostPort: true)
      .WithWaitStrategy(Wait.ForUnixContainer()
        .UntilHttpRequestIsSucceeded(r => r.ForPort(Constants.Toxiproxy.ApiPort).ForPath("/version")))
      .Build();
    await toxiproxy.StartAsync(Ct);

    using var api = new HttpClient
    {
      BaseAddress = new Uri($"http://{toxiproxy.Hostname}:{toxiproxy.GetMappedPublicPort(Constants.Toxiproxy.ApiPort)}"),
    };
    (await api.PostAsJsonAsync("/proxies", new
    {
      name = "rabbitmq",
      listen = $"0.0.0.0:{Constants.Toxiproxy.ProxyPort}",
      upstream = $"{infra.RabbitMq.IpAddress}:5672",
    }, Ct)).EnsureSuccessStatusCode();

    var finished = new TaskCompletionSource<JobFinished>(TaskCreationOptions.RunContinuationsAsynchronously);
    var lost = new TaskCompletionSource<AttemptLost>(TaskCreationOptions.RunContinuationsAsynchronously);
    var observer = infra.CreateBus(cfg => cfg.ReceiveEndpoint($"self-fencing-tests-{Guid.CreateVersion7():N}", e =>
    {
      e.AutoDelete = true;
      e.Durable = false;
      e.Handler<JobFinished>(ctx =>
      {
        if (ctx.Message.JobId == jobId)
        {
          finished.TrySetResult(ctx.Message);
        }
        return Task.CompletedTask;
      });
      e.Handler<AttemptLost>(ctx =>
      {
        if (ctx.Message.JobId == jobId)
        {
          lost.TrySetResult(ctx.Message);
        }
        return Task.CompletedTask;
      });
    }));
    await observer.StartAsync(Ct);

    var runner = new StopRecordingProcessRunner();
    using var host = infra.BuildWorkerHost(runner, new Dictionary<string, string?>
    {
      ["RabbitMq:Host"] = toxiproxy.Hostname,
      ["RabbitMq:Port"] = toxiproxy.GetMappedPublicPort(Constants.Toxiproxy.ProxyPort).ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:HeartBeatSeconds"] = HeartbeatSeconds.ToString(CultureInfo.InvariantCulture),
    });
    try
    {
      await host.StartAsync(Ct);
      await infra.SendRunJobAsync(new RunJob(jobId, 1, "sleep 300", TimeoutSeconds: 600), Ct);
      await runner.Started.WaitAsync(WaitTimeout, Ct);

      (await api.PostAsJsonAsync("/proxies/rabbitmq/toxics", new
      {
        name = "silence",
        type = "timeout",
        attributes = new { timeout = 0 },
      }, Ct)).EnsureSuccessStatusCode();

      var stoppedBy = await runner.Stopped.WaitAsync(WaitTimeout, Ct);
      Assert.Equal(StopKind.Kill, stoppedBy);

      await WaitUntilAsync(async () => await infra.CountRunJobMessagesAsync(Ct) == 1);
      Assert.False(finished.Task.IsCompleted, "JobFinished must not be published after connection loss.");

      (await api.DeleteAsync("/proxies/rabbitmq/toxics/silence", Ct)).EnsureSuccessStatusCode();

      var attemptLost = await lost.Task.WaitAsync(WaitTimeout, Ct);
      Assert.Equal(new AttemptLost(jobId, 1, WorkerInfra.WorkerId), attemptLost);
      await Task.Delay(TimeSpan.FromSeconds(1), Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
      await observer.StopAsync(CancellationToken.None);
    }

    Assert.False(finished.Task.IsCompleted, "JobFinished must not be published after connection loss.");
    Assert.Equal(1, runner.Runs);
  }

  private static async Task WaitUntilAsync(Func<Task<bool>> condition)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    cts.CancelAfter(WaitTimeout);
    while (!await condition())
    {
      await Task.Delay(TimeSpan.FromMilliseconds(200), cts.Token);
    }
  }

  private enum StopKind
  {
    Stop,
    Kill,
  }

  private sealed class StopRecordingProcessRunner : IProcessRunner
  {
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<StopKind> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _runs;

    public Task Started => _started.Task;

    public Task<StopKind> Stopped => _stopped.Task;

    public int Runs => Volatile.Read(ref _runs);

    public async Task<ProcessRunResult> RunAsync(
      ProcessRunRequest request,
      IOutputSink output,
      CancellationToken ct,
      CancellationToken kill)
    {
      if (Interlocked.Increment(ref _runs) > 1)
      {
        return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
      }

      _started.TrySetResult();
      using var any = CancellationTokenSource.CreateLinkedTokenSource(ct, kill);
      try
      {
        await Task.Delay(Timeout.InfiniteTimeSpan, any.Token);
      }
      catch (OperationCanceledException) when (any.IsCancellationRequested)
      {
        _stopped.TrySetResult(kill.IsCancellationRequested ? StopKind.Kill : StopKind.Stop);
      }
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
    }
  }
}
