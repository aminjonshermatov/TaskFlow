using System.Diagnostics.Metrics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using Npgsql;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Coordinator.Dispatching;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Options;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.IntegrationTests.Coordinator.Dispatching;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobDispatcherTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task JobDue_TwoConcurrentDispatcherWorks_AllJobsServedOnce()
  {
    const int JobsCount = 200;

    using var host = await infra.BuildHostAsync(services => services.AddJobDispatcher(), Ct);
    await SeedJobsAsync(host.Services, JobsCount, Ct);

    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var both = Task.WhenAll(
      Task.Run(() => DrainTaskAsync(host.Services, start.Task, Ct)),
      Task.Run(() => DrainTaskAsync(host.Services, start.Task, Ct)));

    start.SetResult();
    var counts = await both;

    Assert.Equal(JobsCount, counts.Sum());

    await using var scope = host.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

    var totalJobDue = await dbContext.Database.SqlQuery<long>($"""
      select count(*) as "Value"
      from outbox_message
      where message_type like '%:JobDue'
      """).SingleAsync(Ct);
    var distinctJobIds = await dbContext.Database.SqlQuery<long>($"""
      select count(distinct body::jsonb -> 'message' ->> 'jobId') as "Value"
      from outbox_message
      where message_type like '%:JobDue'
      """).SingleAsync(Ct);
    Assert.Equal(JobsCount, totalJobDue);
    Assert.Equal(JobsCount, distinctJobIds);
    Assert.False(await dbContext.Jobs.Where(job => job.DueAt != null).AnyAsync(Ct));
  }

  [Fact]
  public async Task JobDue_RowLockedByAnotherTransaction_IsSkippedNotAwaited()
  {
    using var host = await infra.BuildHostAsync(services => services.AddJobDispatcher(), Ct);
    var now = TimeProvider.System.GetUtcNow();
    var jobIds = await SeedJobsAsync(host.Services, [now.AddSeconds(-2), now.AddSeconds(-1)], Ct);
    var lockedId = jobIds[0];
    var freeId = jobIds[1];

    var connectionString = host.Services.GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString;
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync(Ct);
    await using var lockTx = await connection.BeginTransactionAsync(Ct);
    await using (var lockCommand = new NpgsqlCommand(
      "select 1 from jobs where correlation_id = $1 for update", connection, lockTx))
    {
      lockCommand.Parameters.Add(new NpgsqlParameter { Value = lockedId });
      await lockCommand.ExecuteNonQueryAsync(Ct);
    }

    var processed = await DispatchOnceAsync(host.Services, 50, Ct)
      .WaitAsync(TimeSpan.FromSeconds(5), Ct);

    Assert.Equal(1, processed);
    Assert.NotNull(await GetDueAtAsync(host.Services, lockedId, Ct));
    Assert.Null(await GetDueAtAsync(host.Services, freeId, Ct));

    await lockTx.RollbackAsync(Ct);
    Assert.Equal(1, await DispatchOnceAsync(host.Services, 50, Ct));
    Assert.Null(await GetDueAtAsync(host.Services, lockedId, Ct));
  }

  [Fact]
  public async Task JobDue_DueAtInFuture_IsDispatchedOnlyAfterTimeProviderReachesIt()
  {
    var time = new FakeTimeProvider();
    using var host = await infra.BuildHostAsync(services =>
    {
      services.AddJobDispatcher();
      services.AddSingleton<TimeProvider>(time);
    }, Ct);
    var jobIds = await SeedJobsAsync(host.Services, [time.GetUtcNow().AddSeconds(10)], Ct);

    Assert.Equal(0, await DispatchOnceAsync(host.Services, 50, Ct));

    time.Advance(TimeSpan.FromSeconds(9));
    Assert.Equal(0, await DispatchOnceAsync(host.Services, 50, Ct));

    time.Advance(TimeSpan.FromSeconds(1));
    Assert.Equal(1, await DispatchOnceAsync(host.Services, 50, Ct));
    Assert.Null(await GetDueAtAsync(host.Services, jobIds[0], Ct));
  }

  [Fact]
  public async Task WhenMoreThanOneBatchIsDue_HigherPriorityGoesFirst_ThenTheEarlierOne()
  {
    using var host = await infra.BuildHostAsync(services => services.AddJobDispatcher(), Ct);
    var now = TimeProvider.System.GetUtcNow();
    var jobIds = await SeedJobsAsync(host.Services, [now.AddSeconds(-40), now.AddSeconds(-30), now.AddSeconds(-20), now.AddSeconds(-10)], Ct);
    await SetPriorityAsync(host.Services, jobIds[0], JobPriority.Low);
    await SetPriorityAsync(host.Services, jobIds[3], JobPriority.High);

    List<Guid> order = [];
    while (await DispatchOnceAsync(host.Services, 1, Ct) > 0)
    {
      foreach (var jobId in jobIds.Except(order).ToList())
      {
        if (await GetDueAtAsync(host.Services, jobId, Ct) is null)
        {
          order.Add(jobId);
        }
      }
    }

    Assert.Equal([jobIds[3], jobIds[1], jobIds[2], jobIds[0]], order);
  }

  [Fact]
  public async Task Dispatched_counts_committed_jobs_only()
  {
    using var host = await infra.BuildHostAsync(services => services.AddJobDispatcher(), Ct);
    using var dispatched = new MetricCollector<long>(
      host.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, JobMetrics.DispatchedName);
    await SeedJobsAsync(host.Services, 3, Ct);

    Assert.Equal(3, await DispatchOnceAsync(host.Services, 50, Ct));
    Assert.Equal(0, await DispatchOnceAsync(host.Services, 50, Ct));

    Assert.Equal(3, Assert.Single(dispatched.GetMeasurementSnapshot()).Value);
  }

  private static async Task<int> DispatchOnceAsync(IServiceProvider serviceProvider, int batchSize, CancellationToken ct)
  {
    await using var scope = serviceProvider.CreateAsyncScope();
    return await scope.ServiceProvider
      .GetRequiredService<IDueJobDispatcher>()
      .DispatchDueAsync(TimeSpan.FromSeconds(30), batchSize, ct);
  }

  private static async Task SetPriorityAsync(IServiceProvider serviceProvider, Guid jobId, JobPriority priority)
  {
    await using var scope = serviceProvider.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
      .Where(job => job.CorrelationId == jobId)
      .ExecuteUpdateAsync(set => set.SetProperty(job => job.Priority, priority), Ct);
  }

  private static async Task<DateTimeOffset?> GetDueAtAsync(IServiceProvider serviceProvider, Guid jobId, CancellationToken ct)
  {
    await using var scope = serviceProvider.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    return await db.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => job.DueAt)
      .SingleAsync(ct);
  }

  private static async Task<int> DrainTaskAsync(IServiceProvider serviceProvider, Task start, CancellationToken ct)
  {
    await start;
    var total = 0;
    while (true)
    {
      await using var scope = serviceProvider.CreateAsyncScope();
      var processed = await scope.ServiceProvider
        .GetRequiredService<IDueJobDispatcher>()
        .DispatchDueAsync(TimeSpan.FromSeconds(30), 10, ct);
      if (processed == 0)
      {
        return total;
      }
      total += processed;
    }
  }

  private static async Task SeedJobsAsync(IServiceProvider serviceProvider, int jobsCount, CancellationToken ct)
  {
    var dueAt = TimeProvider.System.GetUtcNow().Subtract(TimeSpan.FromSeconds(1));
    await SeedJobsAsync(serviceProvider, Enumerable.Repeat(dueAt, jobsCount).ToList(), ct);
  }

  private static async Task<IReadOnlyList<Guid>> SeedJobsAsync(
    IServiceProvider serviceProvider, IReadOnlyList<DateTimeOffset> dueAts, CancellationToken ct)
  {
    await using var scope = serviceProvider.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(ct);

    var jobs = dueAts
      .Select(dueAt => new JobState
      {
        CorrelationId = Guid.CreateVersion7(),
        CurrentState = JobStatus.Scheduled,
        Command = "echo hi",
        TimeoutSeconds = 10,
        StartAt = dueAt,
        DueAt = dueAt,
        CreatedAt = dueAt,
        UpdatedAt = dueAt
      })
      .ToList();
    await db.Jobs.AddRangeAsync(jobs, ct);
    await db.SaveChangesAsync(ct);

    return jobs.ConvertAll(job => job.CorrelationId);
  }
}
