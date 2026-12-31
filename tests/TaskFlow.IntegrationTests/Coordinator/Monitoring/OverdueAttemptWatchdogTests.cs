using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Monitoring;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Monitoring;

[Collection(InfraCollectionDefinition.Name)]
public sealed class OverdueAttemptWatchdogTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private async Task<Guid> SeedRunningAsync(TimeSpan startedAgo, int maxAttempts = 1, RetryOn retryOn = RetryOn.Lost, int pauseRevision = 0)
  {
    var now = TimeProvider.System.GetUtcNow();
    var created = now - startedAgo - TimeSpan.FromSeconds(1);
    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(created),
      CurrentState = JobStatus.Running,
      Command = "sleep 600",
      TimeoutSeconds = 10,
      MaxAttempts = maxAttempts,
      AttemptLimit = maxAttempts,
      RetryOn = retryOn,
      CurrentAttempt = 1,
      StartAt = created,
      CreatedAt = created,
      UpdatedAt = created,
    };
    job.Attempts.Add(new JobAttempt { JobId = job.CorrelationId, Attempt = 1, WorkerId = "stuck-worker", StartedAt = now - startedAgo, PauseRevision = pauseRevision });

    await using var scope = coordinator.Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.Add(job);
    await db.SaveChangesAsync(Ct);
    return job.CorrelationId;
  }

  private OverdueAttemptWatchdog Watchdog =>
    coordinator.Factory.Services.GetServices<IHostedService>().OfType<OverdueAttemptWatchdog>().Single();

  private async Task<JobHttpResponse> WaitForStatusAsync(Guid jobId, string status)
  {
    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
    while (true)
    {
      var job = await coordinator.Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{jobId}", Ct);
      Assert.NotNull(job);
      if (job.Status == status || DateTime.UtcNow > deadline)
      {
        return job;
      }
      await Task.Delay(200, Ct);
    }
  }

  [Fact]
  public async Task Overdue_attempt_becomes_lost_and_a_fresh_one_keeps_running()
  {
    var overdue = await SeedRunningAsync(TimeSpan.FromHours(1));
    var fresh = await SeedRunningAsync(TimeSpan.FromSeconds(1));

    Assert.True(await Watchdog.CheckOnceAsync(Ct) >= 1);

    var lost = await WaitForStatusAsync(overdue, JobStatus.Lost);
    Assert.Equal(JobStatus.Lost, lost.Status);
    var attempt = Assert.Single(lost.Attempts ?? []);
    Assert.Equal(JobStatus.Lost, attempt.Result);
    Assert.StartsWith("attempt overdue", attempt.Error);

    var running = await coordinator.Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{fresh}", Ct);
    Assert.Equal(JobStatus.Running, running?.Status);
  }

  [Fact]
  public async Task Attempt_that_was_paused_is_overdue_only_after_the_pause_limit()
  {
    var paused = await SeedRunningAsync(TimeSpan.FromMinutes(25), pauseRevision: 2);
    var overdue = await SeedRunningAsync(TimeSpan.FromMinutes(35), pauseRevision: 2);

    await using var scope = coordinator.Factory.Services.CreateAsyncScope();
    var found = await scope.ServiceProvider.GetRequiredService<OverdueAttemptStore>()
      .FindAsync(TimeProvider.System.GetUtcNow(), TimeSpan.FromSeconds(30), 100, Ct);

    Assert.Contains(new OverdueAttempt(overdue, 1), found);
    Assert.DoesNotContain(new OverdueAttempt(paused, 1), found);
  }

  [Fact]
  public async Task Overdue_attempt_is_retried_when_lost_attempts_are_retried()
  {
    var jobId = await SeedRunningAsync(TimeSpan.FromHours(1), maxAttempts: 2, retryOn: RetryOn.Lost);

    await Watchdog.CheckOnceAsync(Ct);

    var job = await WaitForStatusAsync(jobId, JobStatus.Queued);
    Assert.Contains(job.Status, new[] { JobStatus.Retrying, JobStatus.Queued });
    Assert.Equal(JobStatus.Lost, job.Attempts?.First(a => a.Attempt == 1).Result);
  }
}
