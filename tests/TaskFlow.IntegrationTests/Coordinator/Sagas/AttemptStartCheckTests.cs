using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Protocol;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class AttemptStartCheckTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private const string WorkerId = "start-check-worker";

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private async Task<Guid> SeedQueuedAsync(DateTimeOffset? cancelRequestedAt = null)
  {
    var now = TimeProvider.System.GetUtcNow();
    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(),
      CurrentState = JobStatus.Queued,
      Command = "echo hi",
      TimeoutSeconds = 10,
      MaxAttempts = 1,
      AttemptLimit = 1,
      CurrentAttempt = 1,
      CancelRequestedAt = cancelRequestedAt,
      StartAt = now,
      CreatedAt = now,
      UpdatedAt = now,
    };
    job.Attempts.Add(new JobAttempt { JobId = job.CorrelationId, Attempt = 1 });

    await using var scope = coordinator.Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.Add(job);
    await db.SaveChangesAsync(Ct);
    return job.CorrelationId;
  }

  private SagaAttemptStartCheck Check(string workerId = WorkerId) =>
    new(
      coordinator.Factory.Services.GetRequiredService<IBus>().CreateRequestClient<AttemptStarting>(),
      new WorkerIdentity(workerId),
      MsOptions.Create(new JobCancellationOptions { StartCheckTimeout = TimeSpan.FromSeconds(15) }));

  private async Task<JobAttempt> AttemptAsync(Guid jobId)
  {
    await using var scope = coordinator.Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    return await db.Set<JobAttempt>().AsNoTracking().SingleAsync(a => a.JobId == jobId, Ct);
  }

  [Fact]
  public async Task Queued_attempt_is_given_to_one_worker_through_RabbitMQ_and_the_outbox()
  {
    var jobId = await SeedQueuedAsync();

    Assert.Equal(AttemptStartVerdict.Start, (await Check().CheckAsync(jobId, 1, Ct))?.Verdict);
    Assert.Equal(AttemptStartVerdict.Stale, (await Check("another-worker").CheckAsync(jobId, 1, Ct))?.Verdict);

    Assert.Equal(WorkerId, (await AttemptAsync(jobId)).WorkerId);
  }

  [Fact]
  public async Task Queued_job_with_a_cancel_request_is_answered_canceled()
  {
    var jobId = await SeedQueuedAsync(cancelRequestedAt: TimeProvider.System.GetUtcNow());

    Assert.Equal(AttemptStartVerdict.Canceled, (await Check().CheckAsync(jobId, 1, Ct))?.Verdict);

    Assert.Null((await AttemptAsync(jobId)).WorkerId);
  }

  [Fact]
  public async Task Unknown_job_is_answered_stale()
  {
    Assert.Equal(AttemptStartVerdict.Stale, (await Check().CheckAsync(Guid.CreateVersion7(), 1, Ct))?.Verdict);
  }
}
