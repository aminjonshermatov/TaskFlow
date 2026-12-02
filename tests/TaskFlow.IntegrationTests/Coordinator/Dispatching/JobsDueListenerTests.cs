using System.Diagnostics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Options;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Dispatching;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobsDueListenerTests(InfraFixture infra)
{
  private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);
  private static readonly TimeSpan LatencyBudget = TimeSpan.FromSeconds(1);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task JobDue_StartAtNow_IsDispatchedWithinOneSecondDespiteLongPollInterval()
  {
    using var host = await BuildHostAsync(Ct);
    await MigrateAsync(host.Services, Ct);

    await host.StartAsync(Ct);
    try
    {
      await WaitForListenerPidAsync(host.Services, previousPid: null, Ct);
      await AssertDispatchedWithinBudgetAsync(host.Services, Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task JobDue_ListenerConnectionTerminated_ReconnectsAndKeepsLowLatency()
  {
    using var host = await BuildHostAsync(Ct);
    await MigrateAsync(host.Services, Ct);

    await host.StartAsync(Ct);
    try
    {
      var oldPid = await WaitForListenerPidAsync(host.Services, previousPid: null, Ct);

      await ExecuteScalarAsync<bool>(host.Services, $"select pg_terminate_backend({oldPid}) as \"Value\"", Ct);

      var newPid = await WaitForListenerPidAsync(host.Services, previousPid: oldPid, Ct);
      Assert.NotEqual(oldPid, newPid);

      await AssertDispatchedWithinBudgetAsync(host.Services, Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private Task<IHost> BuildHostAsync(CancellationToken ct) =>
    infra.BuildHostAsync(services =>
    {
      services.AddJobDispatcher();
      services.Configure<DispatcherOptions>(options =>
      {
        options.TickInterval = PollInterval;
        options.JobsDueListenerInitialDelay = TimeSpan.FromSeconds(1);
        options.JobsDueListenerMaxDelay = TimeSpan.FromSeconds(1);
      });
    }, ct);

  private static async Task AssertDispatchedWithinBudgetAsync(IServiceProvider services, CancellationToken ct)
  {
    var stopwatch = Stopwatch.StartNew();
    var jobId = await SeedDueJobAsync(services, ct);

    while (await GetDueAtAsync(services, jobId, ct) is not null)
    {
      Assert.True(
        stopwatch.Elapsed < LatencyBudget,
        $"Job {jobId} was not dispatched within {LatencyBudget}; poll interval is {PollInterval}.");
      await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
    }

    Assert.True(stopwatch.Elapsed < LatencyBudget, $"Dispatched after {stopwatch.Elapsed}.");
  }

  private static async Task<int> WaitForListenerPidAsync(IServiceProvider services, int? previousPid, CancellationToken ct)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(15));

    while (true)
    {
      var pid = await ExecuteScalarAsync<int?>(services, $"""
        select pid as "Value"
        from pg_stat_activity
        where datname = current_database()
          and pid <> pg_backend_pid()
          and query ilike {"listen " + PostgresConstants.JobsDueNotificationName}
        limit 1
        """, timeout.Token);
      if (pid is { } found && found != previousPid)
      {
        return found;
      }

      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
  }

  private static async Task<T> ExecuteScalarAsync<T>(IServiceProvider services, FormattableString sql, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    return await db.Database.SqlQuery<T>(sql).SingleOrDefaultAsync(ct) ?? default!;
  }

  private static async Task MigrateAsync(IServiceProvider services, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(ct);
  }

  private static async Task<Guid> SeedDueJobAsync(IServiceProvider services, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var now = TimeProvider.System.GetUtcNow();
    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(),
      CurrentState = JobStatus.Scheduled,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      DueAt = now,
      CreatedAt = now,
      UpdatedAt = now
    };
    db.Jobs.Add(job);
    await db.SaveChangesAsync(ct);
    return job.CorrelationId;
  }

  private static async Task<DateTimeOffset?> GetDueAtAsync(IServiceProvider services, Guid jobId, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    return await db.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => job.DueAt)
      .SingleAsync(ct);
  }
}
