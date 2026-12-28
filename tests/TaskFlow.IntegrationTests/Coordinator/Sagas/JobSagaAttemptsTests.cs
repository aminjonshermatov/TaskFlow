using System.Diagnostics;

using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using MassTransit.Internals;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Options;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobSagaAttemptsTests(InfraFixture infra)
{
  private const string WorkerId = "worker-1";
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
  private static readonly DateTimeOffset StartedAt = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset FinishedAt = StartedAt.AddSeconds(1);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task HappyPath_RecordsAttemptInJobAttempts()
  {
    var jobId = Guid.CreateVersion7();

    using var host = await StartHostAsync(jobId);
    var bus = host.Services.GetRequiredService<IBus>();
    try
    {
      await bus.Publish(new JobDue(jobId), Ct);
      await WaitForStateAsync(host.Services, jobId, JobStatus.Queued);

      await bus.Publish(new JobStarted(jobId, 1, WorkerId, StartedAt), Ct);
      await WaitForStateAsync(host.Services, jobId, JobStatus.Running);

      await bus.Publish(new JobFinished(jobId, 1, WorkerId, JobResult.Succeeded, 0, null, FinishedAt), Ct);
      var job = await WaitForStateAsync(host.Services, jobId, JobStatus.Succeeded);

      Assert.NotNull(job.FinishedAt);
      var attempt = Assert.Single(job.Attempts);
      Assert.Equal(1, attempt.Attempt);
      Assert.Equal(WorkerId, attempt.WorkerId);
      Assert.Equal(StartedAt, attempt.StartedAt);
      Assert.Equal(FinishedAt, attempt.FinishedAt);
      Assert.Equal(JobResult.Succeeded, attempt.Result);
      Assert.Equal(0, attempt.ExitCode);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task JobFinishedBeforeJobStarted_UpdatesTheSameAttemptRow()
  {
    var jobId = Guid.CreateVersion7();

    using var host = await StartHostAsync(jobId);
    var bus = host.Services.GetRequiredService<IBus>();
    try
    {
      await bus.Publish(new JobDue(jobId), Ct);
      await WaitForStateAsync(host.Services, jobId, JobStatus.Queued);

      await bus.Publish(new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 3, "exit code 3", FinishedAt), Ct);
      await WaitForStateAsync(host.Services, jobId, JobStatus.Failed);

      await bus.Publish(new JobStarted(jobId, 1, WorkerId, StartedAt), Ct);
      var job = await WaitAsync(host.Services, jobId, j => j.Attempts.Any(a => a.StartedAt != null));

      Assert.Equal(JobStatus.Failed, job.CurrentState);
      var attempt = Assert.Single(job.Attempts);
      Assert.Equal(StartedAt, attempt.StartedAt);
      Assert.Equal(JobResult.Failed, attempt.Result);
      Assert.Equal(3, attempt.ExitCode);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task FailedAttempt_IsRetriedAfterBackoff_AndNextAttemptGetsItsOwnRow()
  {
    var jobId = Guid.CreateVersion7();

    var backoffSeconds = TimeSpan.FromSeconds(2);
    using var host = await StartHostAsync(jobId, job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
      job.BackoffSeconds = (int)backoffSeconds.TotalSeconds;
    }, services => services.AddJobDispatcher());
    var bus = host.Services.GetRequiredService<IBus>();
    try
    {
      var jobState = await WaitForStateAsync(host.Services, jobId, JobStatus.Queued);

      await bus.Publish(new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 3, "exit code 3", FinishedAt), Ct);
      var retrying = await WaitForStateAsync(host.Services, jobId, JobStatus.Retrying);

      Assert.NotNull(retrying.DueAt);
      Assert.Null(retrying.FinishedAt);
      Assert.Equal(1, retrying.CurrentAttempt);

      Assert.True(retrying.DueAt.Value - jobState.UpdatedAt >= backoffSeconds);

      var job = await WaitAsync(host.Services, jobId, j => j is { CurrentState: JobStatus.Queued, CurrentAttempt: 2 });

      Assert.True(job.UpdatedAt - retrying.UpdatedAt >= backoffSeconds);
      Assert.Null(job.DueAt);
      Assert.Null(job.FinishedAt);
      Assert.Collection(job.Attempts.OrderBy(a => a.Attempt),
        first =>
        {
          Assert.Equal(1, first.Attempt);
          Assert.Equal(JobResult.Failed, first.Result);
          Assert.Equal(3, first.ExitCode);
          Assert.Equal(WorkerId, first.WorkerId);
        },
        second =>
        {
          Assert.Equal(2, second.Attempt);
          Assert.Null(second.Result);
          Assert.Null(second.WorkerId);
        });
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task ZeroBackoff_NextAttemptIsIssuedViaNotify_WithoutWaitingForPoll()
  {
    var pollInterval = TimeSpan.FromMinutes(1);
    var latencyBudget = TimeSpan.FromSeconds(5);
    var jobId = Guid.CreateVersion7();

    using var host = await StartHostAsync(jobId, job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
      job.BackoffSeconds = 0;
      job.DueAt = null;
    }, services =>
    {
      services.AddJobDispatcher();
      services.Configure<DispatcherOptions>(options =>
      {
        options.TickInterval = pollInterval;
        options.JobsDueListenerInitialDelay = TimeSpan.FromSeconds(1);
        options.JobsDueListenerMaxDelay = TimeSpan.FromSeconds(1);
      });
    });
    var bus = host.Services.GetRequiredService<IBus>();
    try
    {
      await WaitForJobsDueListenerAsync(host.Services);

      await bus.Publish(new JobDue(jobId), Ct);
      await WaitForStateAsync(host.Services, jobId, JobStatus.Queued);

      var stopwatch = Stopwatch.StartNew();
      await bus.Publish(new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 1, "exit code 1", FinishedAt), Ct);
      var job = await WaitAsync(host.Services, jobId, j => j is { CurrentState: JobStatus.Queued, CurrentAttempt: 2 });
      stopwatch.Stop();

      Assert.True(stopwatch.Elapsed < latencyBudget,
        $"Attempt 2 was issued after {stopwatch.Elapsed}; budget {latencyBudget}, poll interval {pollInterval}.");
      Assert.Null(job.DueAt);
      Assert.Equal([1, 2], job.Attempts.Select(a => a.Attempt).Order());
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task CancelInRetrying_ThenLateJobDue_KeepsJobCanceledWithoutNewAttempt()
  {
    var jobId = Guid.CreateVersion7();
    var jobDueMessageId = Guid.CreateVersion7();

    using var host = await StartHostAsync(jobId, job =>
    {
      job.CurrentState = JobStatus.Retrying;
      job.CurrentAttempt = 1;
      job.MaxAttempts = 3;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
      job.DueAt = job.CreatedAt.AddMinutes(10);
      job.Attempts.Add(new JobAttempt
      {
        JobId = jobId,
        Attempt = 1,
        WorkerId = WorkerId,
        Result = JobResult.Failed,
        ExitCode = 3,
        FinishedAt = FinishedAt,
      });
    });
    var bus = host.Services.GetRequiredService<IBus>();
    try
    {
      await bus.Publish(new CancelJobRequested(jobId), Ct);
      var canceled = await WaitForStateAsync(host.Services, jobId, JobStatus.Canceled);

      Assert.Null(canceled.DueAt);
      Assert.NotNull(canceled.FinishedAt);

      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = jobDueMessageId, Ct);
      await WaitForConsumedAsync(host.Services, jobDueMessageId);

      var job = await WaitForStateAsync(host.Services, jobId, JobStatus.Canceled);
      Assert.Equal(1, job.CurrentAttempt);
      Assert.Null(job.DueAt);
      Assert.Equal(canceled.UpdatedAt, job.UpdatedAt);
      var attempt = Assert.Single(job.Attempts);
      Assert.Equal(1, attempt.Attempt);
      Assert.Equal(JobResult.Failed, attempt.Result);
      Assert.Equal(3, attempt.ExitCode);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private async Task<IHost> StartHostAsync(
    Guid jobId, Action<JobState>? configureJob = null, Action<IServiceCollection>? configureServices = null)
  {
    var host = await infra.BuildHostAsync(configureServices, Ct);
    try
    {
      await SeedScheduledJobAsync(host.Services, jobId, configureJob);
      await host.StartAsync(Ct);
      var busControl = host.Services.GetRequiredService<IBusControl>();
      Assert.Equal(BusHealthStatus.Healthy,
        await busControl.WaitForHealthStatus(BusHealthStatus.Healthy, TimeSpan.FromSeconds(10)).OrCanceled(Ct));
      return host;
    }
    catch
    {
      host.Dispose();
      throw;
    }
  }

  private static Task<JobState> WaitForStateAsync(IServiceProvider services, Guid jobId, string state) =>
    WaitAsync(services, jobId, job => job.CurrentState == state);

  private static async Task<JobState> WaitAsync(IServiceProvider services, Guid jobId, Func<JobState, bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);

    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        var job = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
          .AsNoTracking()
          .Include(j => j.Attempts)
          .SingleAsync(j => j.CorrelationId == jobId, timeout.Token);
        if (condition(job))
        {
          return job;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }
  }

  private static async Task WaitForConsumedAsync(IServiceProvider services, Guid messageId)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);

    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        var consumed = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Set<InboxState>()
          .AsNoTracking()
          .AnyAsync(i => i.MessageId == messageId && i.Consumed != null, timeout.Token);
        if (consumed)
        {
          return;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }
  }

  private static async Task WaitForJobsDueListenerAsync(IServiceProvider services)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);

    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        var listening = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database
          .SqlQuery<bool>($"""
            select exists(
              select 1 from pg_stat_activity
              where datname = current_database()
                and pid <> pg_backend_pid()
                and query ilike {"listen " + PostgresConstants.JobsDueNotificationName}) as "Value"
            """)
          .SingleAsync(timeout.Token);
        if (listening)
        {
          return;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
  }

  private static async Task SeedScheduledJobAsync(IServiceProvider services, Guid jobId, Action<JobState>? configure)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(Ct);

    var now = TimeProvider.System.GetUtcNow();
    var job = new JobState
    {
      CorrelationId = jobId,
      CurrentState = JobStatus.Scheduled,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      DueAt = now,
      CreatedAt = now,
      UpdatedAt = now,
    };
    configure?.Invoke(job);
    db.Jobs.Add(job);
    await db.SaveChangesAsync(Ct);
  }
}
