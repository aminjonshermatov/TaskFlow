using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

using MassTransit;

using Microsoft.Extensions.Logging.Abstractions;

using RabbitMQ.Client.Exceptions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Terminals;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class CancelJobRabbitMqTests(InfraFixture infra) : IAsyncLifetime
{
  private const int Attempt = 1;

  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
  private static readonly TimeSpan CancelBudget = TimeSpan.FromSeconds(2);

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-cancel-jobs-{Guid.CreateVersion7():N}");
  private CgroupTestRoot? _cgroupRoot;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
    _cgroupRoot = CgroupTestRoot.Create();
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    if (_cgroupRoot is not null)
    {
      await _cgroupRoot.DisposeAsync();
    }

    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }

  [Fact]
  public async Task CancelJob_StopsRunningSleepWithinBudget_RemovesItsCgroup_AndReportsCanceled()
  {
    var jobId = Guid.CreateVersion7();
    await infra.PrepareRunJobQueueAsync(Ct);

    var events = new ObservedEvents();
    var bus = await StartObserverAsync(events);
    using var host = infra.BuildWorkerHost(CreateRunner());
    await host.StartAsync(Ct);
    try
    {
      await AssertControlQueueIsExclusiveToTheWorkerAsync();
      await infra.SendRunJobAsync(new RunJob(jobId, Attempt, "sleep 60", TimeoutSeconds: 120), Ct);
      await events.WaitForAsync<JobStarted>(e => e.JobId == jobId);
      var cgroupPath = Path.Combine(_cgroupRoot!.Path, "jobs", string.Create(CultureInfo.InvariantCulture, $"{jobId}-{Attempt}"));
      var pids = await WaitForProcessesAsync(cgroupPath);

      var stopwatch = Stopwatch.StartNew();
      await bus.Publish(new CancelJob(jobId), Ct);
      await WaitUntilGoneAsync(pids);
      var stoppedAfter = stopwatch.Elapsed;

      var finished = await events.WaitForAsync<JobFinished>(e => e.JobId == jobId);
      Assert.True(stoppedAfter <= CancelBudget, $"Processes were still alive {stoppedAfter} after CancelJob.");
      Assert.Equal(JobResult.Canceled, finished.Result);
      Assert.Equal(Attempt, finished.Attempt);
      Assert.Null(finished.ExitCode);
      Assert.False(Directory.Exists(cgroupPath), $"Cgroup '{cgroupPath}' was not removed.");
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
      await bus.StopAsync(CancellationToken.None);
    }
  }

  private async Task AssertControlQueueIsExclusiveToTheWorkerAsync()
  {
    await using var connection = await infra.CreateRabbitConnectionAsync(Ct);
    await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

    var locked = await Assert.ThrowsAsync<OperationInterruptedException>(() =>
      channel.QueueDeclarePassiveAsync(CancelJobConsumerDefinition.QueueName(WorkerInfra.WorkerId), Ct));
    Assert.Equal((ushort)405, locked.ShutdownReason?.ReplyCode);
  }

  private ProcessRunner CreateRunner()
  {
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = _cgroupRoot!.Path });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    cgroups.EnableControllers();
    var terminals = new AttemptTerminals(options, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    return new ProcessRunner(options, cgroups, new NoResourceTransfers(), terminals, TestHolds.Create(terminals), TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
  }

  private static async Task<int[]> WaitForProcessesAsync(string cgroupPath)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    cts.CancelAfter(WaitTimeout);
    var procs = Path.Combine(cgroupPath, "command", "cgroup.procs");
    while (true)
    {
      if (File.Exists(procs))
      {
        int[] pids = [.. (await File.ReadAllLinesAsync(procs, cts.Token))
          .Where(line => line.Length > 0)
          .Select(line => int.Parse(line, CultureInfo.InvariantCulture))];
        if (pids.Length > 0)
        {
          return pids;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(20), cts.Token);
    }
  }

  private static async Task WaitUntilGoneAsync(int[] pids)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    cts.CancelAfter(WaitTimeout);
    while (pids.Any(pid => Directory.Exists($"/proc/{pid}")))
    {
      await Task.Delay(TimeSpan.FromMilliseconds(20), cts.Token);
    }
  }

  private async Task<IBusControl> StartObserverAsync(ObservedEvents events)
  {
    var bus = infra.CreateBus(cfg => cfg.ReceiveEndpoint($"cancel-job-tests-{Guid.CreateVersion7():N}", e =>
    {
      e.AutoDelete = true;
      e.Durable = false;
      e.Handler<JobStarted>(ctx =>
      {
        events.Add(ctx.Message);
        return Task.CompletedTask;
      });
      e.Handler<JobFinished>(ctx =>
      {
        events.Add(ctx.Message);
        return Task.CompletedTask;
      });
    }));
    await bus.StartAsync(Ct);
    return bus;
  }

  private sealed class ObservedEvents
  {
    private readonly ConcurrentQueue<object> _messages = new();

    public void Add(object message) => _messages.Enqueue(message);

    public async Task<T> WaitForAsync<T>(Func<T, bool> predicate)
    {
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      cts.CancelAfter(WaitTimeout);
      while (true)
      {
        foreach (var message in _messages.OfType<T>())
        {
          if (predicate(message))
          {
            return message;
          }
        }
        await Task.Delay(TimeSpan.FromMilliseconds(20), cts.Token);
      }
    }
  }
}
