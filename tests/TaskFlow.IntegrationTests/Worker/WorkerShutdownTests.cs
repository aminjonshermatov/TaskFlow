using System.Collections.Concurrent;

using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Execution;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class WorkerShutdownTests(InfraFixture infra)
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
  private static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(200);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task StopDuringLongJob_WaitsShutdownJobWait_ThenReportsWorkerShutdown()
  {
    var shutdownJobWait = TimeSpan.FromSeconds(2);
    var runner = new WaitingProcessRunner(runFor: Timeout.InfiniteTimeSpan);

    var (finished, stopBegan) = await RunAndStopAsync(runner, shutdownJobWait);

    Assert.Equal(JobResult.Failed, finished.Result);
    Assert.Equal(RunJobConsumer.WorkerShutdownError, finished.Error);
    Assert.NotNull(runner.CanceledAt);
    Assert.True(
      runner.CanceledAt.Value - stopBegan >= shutdownJobWait - Tolerance,
      $"The job was canceled {runner.CanceledAt.Value - stopBegan} after stop began, expected at least {shutdownJobWait}.");
    Assert.Equal(0u, await infra.CountRunJobMessagesAsync(Ct));
  }

  [Fact]
  public async Task StopDuringSeveralJobs_StopsThemTogether_AndReportsEach()
  {
    var shutdownJobWait = TimeSpan.FromSeconds(3);
    Guid[] jobIds = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];
    await infra.PrepareRunJobQueueAsync(Ct);
    var finished = new ConcurrentDictionary<Guid, JobFinished>();
    var observer = infra.CreateBus(cfg => cfg.ReceiveEndpoint($"worker-shutdown-tests-{Guid.CreateVersion7():N}", e =>
    {
      e.AutoDelete = true;
      e.Durable = false;
      e.Handler<JobFinished>(ctx =>
      {
        finished.TryAdd(ctx.Message.JobId, ctx.Message);
        return Task.CompletedTask;
      });
    }));
    await observer.StartAsync(Ct);
    try
    {
      var runner = new WaitingProcessRunner(runFor: Timeout.InfiniteTimeSpan, expected: jobIds.Length);
      using var host = infra.BuildWorkerHost(runner, new Dictionary<string, string?>
      {
        ["WorkerShutdown:ShutdownJobWait"] = shutdownJobWait.ToString(),
        ["Worker:Slots"] = "3",
      });
      await host.StartAsync(Ct);
      foreach (var jobId in jobIds)
      {
        await infra.SendRunJobAsync(new RunJob(jobId, 1, "sleep 300", TimeoutSeconds: 600), Ct);
      }
      await runner.Started.WaitAsync(WaitTimeout, Ct);

      var stopBegan = TimeProvider.System.GetTimestamp();
      await host.StopAsync(CancellationToken.None);
      var took = TimeProvider.System.GetElapsedTime(stopBegan);

      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      timeout.CancelAfter(WaitTimeout);
      while (!jobIds.All(finished.ContainsKey))
      {
        await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
      }
      Assert.All(jobIds, jobId => Assert.Equal((JobResult.Failed, RunJobConsumer.WorkerShutdownError), (finished[jobId].Result, finished[jobId].Error)));
      Assert.InRange(took, shutdownJobWait - Tolerance, shutdownJobWait * 2);
      Assert.Equal(0u, await infra.CountRunJobMessagesAsync(Ct));
    }
    finally
    {
      await observer.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task StopDuringShortJob_LetsTheJobFinish()
  {
    var runner = new WaitingProcessRunner(runFor: TimeSpan.FromSeconds(1));

    var (finished, _) = await RunAndStopAsync(runner, shutdownJobWait: TimeSpan.FromSeconds(10));

    Assert.Equal(JobResult.Succeeded, finished.Result);
    Assert.Null(runner.CanceledAt);
    Assert.Equal(0u, await infra.CountRunJobMessagesAsync(Ct));
  }

  private async Task<(JobFinished Finished, DateTimeOffset StopBegan)> RunAndStopAsync(
    WaitingProcessRunner runner,
    TimeSpan shutdownJobWait)
  {
    var jobId = Guid.CreateVersion7();
    await infra.PrepareRunJobQueueAsync(Ct);

    var finished = new TaskCompletionSource<JobFinished>(TaskCreationOptions.RunContinuationsAsynchronously);
    var observer = infra.CreateBus(cfg => cfg.ReceiveEndpoint($"worker-shutdown-tests-{Guid.CreateVersion7():N}", e =>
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
    }));

    await observer.StartAsync(Ct);
    try
    {
      using var host = infra.BuildWorkerHost(runner, new Dictionary<string, string?>
      {
        ["WorkerShutdown:ShutdownJobWait"] = shutdownJobWait.ToString(),
      });
      await host.StartAsync(Ct);

      await infra.SendRunJobAsync(new RunJob(jobId, 1, "sleep 300", TimeoutSeconds: 600), Ct);
      await runner.Started.WaitAsync(WaitTimeout, Ct);

      var stopBegan = TimeProvider.System.GetUtcNow();
      await host.StopAsync(CancellationToken.None);

      return (await finished.Task.WaitAsync(WaitTimeout, Ct), stopBegan);
    }
    finally
    {
      await observer.StopAsync(CancellationToken.None);
    }
  }

  private sealed class WaitingProcessRunner(TimeSpan runFor, int expected = 1) : IProcessRunner
  {
    private int _runs;
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => _started.Task;

    public DateTimeOffset? CanceledAt { get; private set; }

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      if (Interlocked.Increment(ref _runs) == expected)
      {
        _started.TrySetResult();
      }
      try
      {
        await Task.Delay(runFor, ct);
        return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested)
      {
        CanceledAt = TimeProvider.System.GetUtcNow();
        return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
      }
    }
  }
}
