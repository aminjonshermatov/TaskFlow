using System.Collections.Concurrent;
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
  public async Task SilentConnectionLoss_KillsEveryAttemptImmediately_AndPublishesNoJobFinished()
  {
    Guid[] jobIds = [Guid.CreateVersion7(), Guid.CreateVersion7()];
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

    var finished = new ConcurrentQueue<JobFinished>();
    var lost = new ConcurrentQueue<AttemptLost>();
    var observer = infra.CreateBus(cfg => cfg.ReceiveEndpoint($"self-fencing-tests-{Guid.CreateVersion7():N}", e =>
    {
      e.AutoDelete = true;
      e.Durable = false;
      e.Handler<JobFinished>(ctx =>
      {
        if (jobIds.Contains(ctx.Message.JobId))
        {
          finished.Enqueue(ctx.Message);
        }
        return Task.CompletedTask;
      });
      e.Handler<AttemptLost>(ctx =>
      {
        if (jobIds.Contains(ctx.Message.JobId))
        {
          lost.Enqueue(ctx.Message);
        }
        return Task.CompletedTask;
      });
    }));
    await observer.StartAsync(Ct);

    var runner = new StopRecordingProcessRunner(expected: jobIds.Length);
    using var host = infra.BuildWorkerHost(runner, new Dictionary<string, string?>
    {
      ["RabbitMq:Host"] = toxiproxy.Hostname,
      ["RabbitMq:Port"] = toxiproxy.GetMappedPublicPort(Constants.Toxiproxy.ProxyPort).ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:HeartBeatSeconds"] = HeartbeatSeconds.ToString(CultureInfo.InvariantCulture),
    });
    try
    {
      await host.StartAsync(Ct);
      foreach (var jobId in jobIds)
      {
        await infra.SendRunJobAsync(new RunJob(jobId, 1, "sleep 300", TimeoutSeconds: 600), Ct);
      }
      await runner.Started.WaitAsync(WaitTimeout, Ct);

      (await api.PostAsJsonAsync("/proxies/rabbitmq/toxics", new
      {
        name = "silence",
        type = "timeout",
        attributes = new { timeout = 0 },
      }, Ct)).EnsureSuccessStatusCode();

      var stoppedBy = await runner.Stopped.WaitAsync(WaitTimeout, Ct);
      Assert.Equal([StopKind.Kill, StopKind.Kill], stoppedBy);

      await WaitUntilAsync(async () => await infra.CountRunJobMessagesAsync(Ct) == jobIds.Length);
      Assert.Empty(finished);

      (await api.DeleteAsync("/proxies/rabbitmq/toxics/silence", Ct)).EnsureSuccessStatusCode();

      await WaitUntilAsync(() => Task.FromResult(lost.Count >= jobIds.Length));
      Assert.Equal(
        jobIds.Select(jobId => new AttemptLost(jobId, 1, WorkerInfra.WorkerId)),
        lost.Distinct().OrderBy(message => Array.IndexOf(jobIds, message.JobId)));
      await Task.Delay(TimeSpan.FromSeconds(1), Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
      await observer.StopAsync(CancellationToken.None);
    }

    Assert.Empty(finished);
    Assert.Equal(jobIds.Length, runner.Runs);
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

  private sealed class StopRecordingProcessRunner(int expected) : IProcessRunner
  {
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<StopKind[]> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Queue<StopKind> _stops = new();
    private int _runs;

    public Task Started => _started.Task;

    public Task<StopKind[]> Stopped => _stopped.Task;

    public int Runs => Volatile.Read(ref _runs);

    public async Task<ProcessRunResult> RunAsync(
      ProcessRunRequest request,
      IOutputSink output,
      CancellationToken ct,
      CancellationToken kill)
    {
      var run = Interlocked.Increment(ref _runs);
      if (run > expected)
      {
        return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
      }

      if (run == expected)
      {
        _started.TrySetResult();
      }
      using var any = CancellationTokenSource.CreateLinkedTokenSource(ct, kill);
      try
      {
        await Task.Delay(Timeout.InfiniteTimeSpan, any.Token);
      }
      catch (OperationCanceledException) when (any.IsCancellationRequested)
      {
        lock (_stops)
        {
          _stops.Enqueue(kill.IsCancellationRequested ? StopKind.Kill : StopKind.Stop);
          if (_stops.Count == expected)
          {
            _stopped.TrySetResult([.. _stops]);
          }
        }
      }
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
    }
  }
}
