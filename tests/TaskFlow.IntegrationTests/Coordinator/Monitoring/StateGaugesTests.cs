using System.Diagnostics.Metrics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Monitoring;
using TaskFlow.Coordinator.Workers;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;

using WorkerRow = TaskFlow.Persistence.Entities.Worker;

namespace TaskFlow.IntegrationTests.Coordinator.Monitoring;

[Collection(InfraCollectionDefinition.Name)]
public sealed class StateGaugesTests(InfraFixture infra)
{
  private static readonly TimeSpan AliveWindow = TimeSpan.FromSeconds(15);
  private static readonly TimeSpan StuckGrace = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Empty_database_gives_zeros()
  {
    using var host = await BuildMigratedHostAsync();
    var now = Now();

    var snapshot = await ReadAsync(host.Services, now);

    Assert.Equal(new StateSnapshot(now, 0, 0, 0), snapshot);
  }

  [Fact]
  public async Task Snapshot_counts_by_the_rules_of_the_alerts()
  {
    using var host = await BuildMigratedHostAsync();
    var now = Now();
    await SeedAsync(host.Services, db =>
    {
      db.Jobs.Add(Job(JobStatus.Queued, updatedAt: now.AddSeconds(-120)));
      db.Jobs.Add(Job(JobStatus.Queued, updatedAt: now.AddSeconds(-30)));
      db.Jobs.Add(Job(JobStatus.Scheduled, updatedAt: now.AddHours(-1)));

      db.Jobs.Add(Running(timeoutSeconds: 10, (1, now.AddSeconds(-41))));
      db.Jobs.Add(Running(timeoutSeconds: 10, (1, now.AddSeconds(-39))));
      db.Jobs.Add(Running(timeoutSeconds: 10, (1, now.AddHours(-1)), (2, now.AddSeconds(-1))));
      var paused = Running(timeoutSeconds: 10, (1, now.AddMinutes(-25)));
      paused.Attempts[0].PauseRevision = 1;
      db.Jobs.Add(paused);
      var finished = Running(timeoutSeconds: 10, (1, now.AddHours(-1)));
      finished.CurrentState = JobStatus.Succeeded;
      db.Jobs.Add(finished);

      db.Workers.Add(Worker("alive", now.AddSeconds(-5)));
      db.Workers.Add(Worker("on-the-edge", now - AliveWindow));
      db.Workers.Add(Worker("dead", now.AddSeconds(-20)));
    });

    var snapshot = await ReadAsync(host.Services, now);

    Assert.Equal(120, snapshot.OldestQueuedAgeSeconds, precision: 3);
    Assert.Equal(1, snapshot.StuckRunning);
    Assert.Equal(1, snapshot.WorkersAlive);
  }

  [Fact]
  public async Task Running_service_reports_the_snapshot_with_the_configured_alive_window()
  {
    using var host = await BuildMigratedHostAsync(new Dictionary<string, string?>
    {
      ["Workers:AliveWindow"] = "00:10:00",
    });
    await SeedAsync(host.Services, db =>
    {
      db.Workers.Add(Worker("w-1", Now()));
      db.Workers.Add(Worker("w-2", Now().AddMinutes(-2)));
    });
    using var workersAlive = new MetricCollector<long>(
      host.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, StateGauges.WorkersAliveName);

    await host.StartAsync(Ct);
    try
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      timeout.CancelAfter(TimeSpan.FromSeconds(30));
      while (true)
      {
        workersAlive.RecordObservableInstruments();
        if (workersAlive.LastMeasurement is { Value: 2 })
        {
          break;
        }
        await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
      }
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private static DateTimeOffset Now()
  {
    var now = TimeProvider.System.GetUtcNow();
    return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
  }

  private async Task<IHost> BuildMigratedHostAsync(IReadOnlyDictionary<string, string?>? settings = null)
  {
    var host = await infra.BuildHostAsync(settings ?? new Dictionary<string, string?>(), services =>
    {
      services.AddWorkerRegistry();
      services.AddStateGauges();
    }, Ct);
    await using var scope = host.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(Ct);
    return host;
  }

  private static async Task<StateSnapshot> ReadAsync(IServiceProvider services, DateTimeOffset now)
  {
    await using var scope = services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<StateSnapshotStore>()
      .ReadAsync(now, AliveWindow, StuckGrace, Ct);
  }

  private static async Task SeedAsync(IServiceProvider services, Action<TaskFlowDbContext> seed)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    seed(db);
    await db.SaveChangesAsync(Ct);
  }

  private static JobState Job(string state, DateTimeOffset updatedAt)
  {
    var createdAt = updatedAt.AddHours(-2);
    return new JobState
    {
      CorrelationId = Guid.CreateVersion7(),
      CurrentState = state,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = createdAt,
      CreatedAt = createdAt,
      UpdatedAt = updatedAt,
    };
  }

  private static JobState Running(int timeoutSeconds, params (int Attempt, DateTimeOffset StartedAt)[] attempts)
  {
    var job = Job(JobStatus.Running, updatedAt: attempts[^1].StartedAt);
    job.TimeoutSeconds = timeoutSeconds;
    job.CurrentAttempt = attempts[^1].Attempt;
    job.Attempts.AddRange(attempts.Select(a => new JobAttempt
    {
      JobId = job.CorrelationId,
      Attempt = a.Attempt,
      WorkerId = "w",
      StartedAt = a.StartedAt,
    }));
    return job;
  }

  private static WorkerRow Worker(string id, DateTimeOffset lastSeenAt) =>
    new() { Id = $"{id}-{Guid.CreateVersion7()}", Host = "host", LastSeenAt = lastSeenAt };
}
