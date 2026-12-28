using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Options;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunRowLockTests(InfraFixture infra)
{
  private const int Tasks = 300;
  private const string RunningRun = "running";
  private const string SucceededRun = "succeeded";

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Completions_of_one_big_run_on_two_coordinators_wait_for_the_row_lock_instead_of_failing()
  {
    var logs = new RowConflictLog();
    var faults = new ConsumeFaults();
    using var first = await infra.BuildHostAsync(services => services.AddSingleton<ILoggerProvider>(logs), Ct);
    var connectionString = first.Services.GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString;
    using var second = await infra.BuildHostAsync(
      new Dictionary<string, string?> { ["Postgres:ConnectionString"] = connectionString },
      services => services.AddSingleton<ILoggerProvider>(logs), Ct);
    var (runId, jobIds) = await SeedRunAsync(first.Services);
    first.Services.GetRequiredService<IBus>().ConnectConsumeObserver(faults);
    second.Services.GetRequiredService<IBus>().ConnectConsumeObserver(faults);

    await Task.WhenAll(first.StartAsync(Ct), second.StartAsync(Ct));
    try
    {
      var bus = first.Services.GetRequiredService<IBus>();
      await Task.WhenAll(jobIds.Select(jobId => bus.Publish(new JobCompleted(runId, jobId, JobStatus.Succeeded), Ct)));

      var run = await WaitForRunAsync(first.Services, runId, SucceededRun);

      Assert.Equal(0, faults.Count);
      Assert.Equal(0, logs.Count);
      Assert.All(run.Tasks, task => Assert.Equal(JobStatus.Succeeded, task.Status));
    }
    finally
    {
      await Task.WhenAll(first.StopAsync(CancellationToken.None), second.StopAsync(CancellationToken.None));
    }
  }

  private static async Task<(Guid RunId, List<Guid> JobIds)> SeedRunAsync(IServiceProvider services)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(Ct);

    var now = TimeProvider.System.GetUtcNow();
    var runId = Guid.CreateVersion7();
    db.Set<RunState>().Add(new RunState { CorrelationId = runId, CurrentState = RunningRun, CreatedAt = now, UpdatedAt = now });
    await db.SaveChangesAsync(Ct);

    var jobIds = Enumerable.Range(0, Tasks).Select(_ => Guid.CreateVersion7()).ToList();
    for (var i = 0; i < Tasks; i++)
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
    return (runId, jobIds);
  }

  private static async Task<RunState> WaitForRunAsync(IServiceProvider services, Guid runId, string state)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(90));
    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        var run = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Set<RunState>()
          .AsNoTracking()
          .Include(r => r.Tasks)
          .SingleAsync(r => r.CorrelationId == runId, timeout.Token);
        if (run.CurrentState == state)
        {
          return run;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
    }
  }
}

file sealed class ConsumeFaults : IConsumeObserver
{
  private int _count;

  public int Count => Volatile.Read(ref _count);

  public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class
  {
    Interlocked.Increment(ref _count);
    return Task.CompletedTask;
  }

  public Task PreConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;

  public Task PostConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;
}

file sealed class RowConflictLog : ILoggerProvider, ILogger
{
  private int _count;

  public int Count => Volatile.Read(ref _count);

  public ILogger CreateLogger(string categoryName) => this;

  public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

  public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

  public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
  {
    for (var e = exception; e is not null; e = e.InnerException)
    {
      if (e is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
      {
        Interlocked.Increment(ref _count);
        return;
      }
    }
  }

  public void Dispose()
  {
  }
}
