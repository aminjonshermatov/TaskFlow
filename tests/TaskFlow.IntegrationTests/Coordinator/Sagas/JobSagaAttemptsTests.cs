using MassTransit;
using MassTransit.Internals;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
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

  private async Task<IHost> StartHostAsync(Guid jobId)
  {
    var host = await infra.BuildHostAsync(ct: Ct);
    try
    {
      await SeedScheduledJobAsync(host.Services, jobId);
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

  private static async Task SeedScheduledJobAsync(IServiceProvider services, Guid jobId)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(Ct);

    var now = TimeProvider.System.GetUtcNow();
    db.Jobs.Add(new JobState
    {
      CorrelationId = jobId,
      CurrentState = JobStatus.Scheduled,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      DueAt = now,
      CreatedAt = now,
      UpdatedAt = now,
    });
    await db.SaveChangesAsync(Ct);
  }
}
