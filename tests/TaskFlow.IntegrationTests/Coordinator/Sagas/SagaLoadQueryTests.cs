using System.Collections.Concurrent;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class SagaLoadQueryTests(InfraFixture infra)
{
  private const string CommandCategory = "Microsoft.EntityFrameworkCore.Database.Command";
  private const string RowLock = "FOR UPDATE";

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Job_saga_locks_its_row_alone_and_reads_attempts_after_the_lock()
  {
    var sql = new SqlLog();
    using var host = await BuildHostAsync(sql);
    var jobId = Guid.CreateVersion7();
    await QueuedJob.SeedAsync(host.Services, jobId, Ct);

    await host.StartAsync(Ct);
    try
    {
      await host.Services.GetRequiredService<IBus>()
        .Publish(new JobStarted(jobId, 1, "worker-1", TimeProvider.System.GetUtcNow()), Ct);
      await WaitUntilAsync(host.Services, db => db.Jobs.AnyAsync(j => j.CorrelationId == jobId && j.CurrentState == JobStatus.Running, Ct));

      AssertLockedAlone(sql, "jobs", "job_attempts");
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task Run_saga_locks_its_row_alone_and_reads_tasks_and_edges_after_the_lock()
  {
    var sql = new SqlLog();
    using var host = await BuildHostAsync(sql);
    var (runId, jobId) = await SeedRunAsync(host.Services);

    await host.StartAsync(Ct);
    try
    {
      await host.Services.GetRequiredService<IBus>().Publish(new JobCompleted(runId, jobId, JobStatus.Succeeded), Ct);
      await WaitUntilAsync(host.Services, db => db.Set<RunTask>().AnyAsync(t => t.JobId == jobId && t.Status != null, Ct));

      AssertLockedAlone(sql, "runs", "run_tasks", "job_edges");
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private Task<IHost> BuildHostAsync(SqlLog sql) =>
    infra.BuildHostAsync(services => services
      .AddSingleton<ILoggerProvider>(sql)
      .AddLogging(logging => logging.AddFilter<SqlLog>(CommandCategory, LogLevel.Information)), Ct);

  private static void AssertLockedAlone(SqlLog sql, string table, params string[] related)
  {
    var locks = sql.Commands.Where(command => command.Contains(RowLock, StringComparison.Ordinal)
      && command.Contains($"FROM \"{table}\"", StringComparison.Ordinal)).ToList();
    Assert.NotEmpty(locks);
    Assert.Contains(locks, command => related.All(name => !command.Contains(name, StringComparison.Ordinal)));
  }

  private static async Task<(Guid RunId, Guid JobId)> SeedRunAsync(IServiceProvider services)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(Ct);

    var now = TimeProvider.System.GetUtcNow();
    var runId = Guid.CreateVersion7();
    db.Set<RunState>().Add(new RunState { CorrelationId = runId, CurrentState = "running", CreatedAt = now, UpdatedAt = now });
    await db.SaveChangesAsync(Ct);

    var jobIds = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
    for (var i = 0; i < jobIds.Length; i++)
    {
      var key = $"t{i}";
      db.Jobs.Add(new JobState
      {
        CorrelationId = jobIds[i],
        CurrentState = JobStatus.Succeeded,
        Command = "true",
        TimeoutSeconds = 10,
        MaxAttempts = 1,
        AttemptLimit = 1,
        CurrentAttempt = 1,
        StartAt = now,
        CreatedAt = now,
        UpdatedAt = now,
        FinishedAt = now,
        RunId = runId,
        TaskKey = key,
      });
      db.Set<RunTask>().Add(new RunTask { RunId = runId, JobId = jobIds[i], TaskKey = key, Released = true });
    }
    await db.SaveChangesAsync(Ct);
    return (runId, jobIds[0]);
  }

  private static async Task WaitUntilAsync(IServiceProvider services, Func<TaskFlowDbContext, Task<bool>> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(30));
    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        if (await condition(scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>()))
        {
          return;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }
  }

  private sealed class SqlLog : ILoggerProvider
  {
    public ConcurrentQueue<string> Commands { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CommandLogger(categoryName, Commands);

    public void Dispose()
    {
    }

    private sealed class CommandLogger(string category, ConcurrentQueue<string> commands) : ILogger
    {
      public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

      public bool IsEnabled(LogLevel logLevel) => category == CommandCategory;

      public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
      {
        if (IsEnabled(logLevel))
        {
          commands.Enqueue(formatter(state, exception));
        }
      }
    }
  }
}
