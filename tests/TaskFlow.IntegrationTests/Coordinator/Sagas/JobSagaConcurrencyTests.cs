using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Options;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobSagaConcurrencyTests(InfraFixture infra)
{
  private const int Events = 30;
  private const int CrossCoordinatorEvents = 200;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Concurrent_events_of_one_job_are_all_consumed_without_serialization_failures()
  {
    var logs = new SerializationFailureLog();
    var faults = new FaultCounter();
    using var host = await infra.BuildHostAsync(services => services.AddSingleton<ILoggerProvider>(logs), Ct);
    var jobId = Guid.CreateVersion7();
    await SeedQueuedJobAsync(host.Services, jobId);
    host.Services.GetRequiredService<IBus>().ConnectConsumeObserver(faults);

    await host.StartAsync(Ct);
    try
    {
      var bus = host.Services.GetRequiredService<IBus>();
      var startedAt = TimeProvider.System.GetUtcNow();
      var messageIds = Enumerable.Range(0, Events).Select(_ => NewId.NextGuid()).ToList();
      await Task.WhenAll(messageIds.Select(id =>
        bus.Publish(new JobStarted(jobId, 1, "worker-1", startedAt), ctx => ctx.MessageId = id, Ct)));

      await WaitForConsumedAsync(host.Services, messageIds);

      Assert.Equal(0, faults.Count);
      Assert.Equal(0, logs.Count);
      await using var scope = host.Services.CreateAsyncScope();
      var job = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
        .AsNoTracking().Include(j => j.Attempts).SingleAsync(j => j.CorrelationId == jobId, Ct);
      Assert.Equal(JobStatus.Running, job.CurrentState);
      Assert.Equal("worker-1", Assert.Single(job.Attempts).WorkerId);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task Concurrent_events_of_one_job_on_two_coordinators_are_not_faulted()
  {
    var faults = new FaultCounter();
    var logs = new SerializationFailureLog();
    using var first = await infra.BuildHostAsync(services => services.AddSingleton<ILoggerProvider>(logs), Ct);
    var connectionString = first.Services.GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString;
    using var second = await infra.BuildHostAsync(
      new Dictionary<string, string?> { ["Postgres:ConnectionString"] = connectionString },
      services => services.AddSingleton<ILoggerProvider>(logs), Ct);
    var jobId = Guid.CreateVersion7();
    await SeedQueuedJobAsync(first.Services, jobId);
    first.Services.GetRequiredService<IBus>().ConnectConsumeObserver(faults);
    second.Services.GetRequiredService<IBus>().ConnectConsumeObserver(faults);

    await Task.WhenAll(first.StartAsync(Ct), second.StartAsync(Ct));
    try
    {
      var bus = first.Services.GetRequiredService<IBus>();
      var startedAt = TimeProvider.System.GetUtcNow();
      var messageIds = Enumerable.Range(0, CrossCoordinatorEvents).Select(_ => NewId.NextGuid()).ToList();
      await Task.WhenAll(messageIds.Select(id =>
        bus.Publish(new JobStarted(jobId, 1, "worker-1", startedAt), ctx => ctx.MessageId = id, Ct)));

      await WaitForConsumedAsync(first.Services, messageIds);

      Assert.Equal(0, faults.Count);
      Assert.True(logs.Count > 0, "the coordinators never collided: the test does not exercise cross-coordinator contention");
    }
    finally
    {
      await Task.WhenAll(first.StopAsync(CancellationToken.None), second.StopAsync(CancellationToken.None));
    }
  }

  private static async Task WaitForConsumedAsync(IServiceProvider services, List<Guid> messageIds)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(60));
    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        var consumed = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Set<InboxState>()
          .AsNoTracking()
          .CountAsync(i => messageIds.Contains(i.MessageId) && i.Consumed != null, timeout.Token);
        if (consumed == messageIds.Count)
        {
          return;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }
  }

  private static async Task SeedQueuedJobAsync(IServiceProvider services, Guid jobId)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(Ct);

    var now = TimeProvider.System.GetUtcNow();
    db.Jobs.Add(new JobState
    {
      CorrelationId = jobId,
      CurrentState = JobStatus.Queued,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      CurrentAttempt = 1,
      CreatedAt = now,
      UpdatedAt = now,
      Attempts = [new JobAttempt { JobId = jobId, Attempt = 1 }],
    });
    await db.SaveChangesAsync(Ct);
  }
}

file sealed class FaultCounter : IConsumeObserver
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

file sealed class SerializationFailureLog : ILoggerProvider, ILogger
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
      if (e is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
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
