using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineStartCheckTests
{
  private const string WorkerId = "worker-1";
  private const string OtherWorkerId = "worker-2";

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static Guid Seed(
    JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt = 1, Action<JobState>? configure = null)
  {
    var jobId = Guid.CreateVersion7();
    var now = harness.Time.GetUtcNow();
    harness.Seed(jobId, job =>
    {
      job.CurrentState = state(harness.Machine).Name;
      job.Command = "echo hi";
      job.TimeoutSeconds = 60;
      job.CurrentAttempt = attempt;
      job.CreatedAt = now;
      job.UpdatedAt = now;
      job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = attempt });
      configure?.Invoke(job);
    });
    return jobId;
  }

  private static async Task<AttemptStartVerdict> AskAsync(JobStateMachineHarness harness, Guid jobId, int attempt = 1, string workerId = WorkerId)
  {
    var client = harness.Harness.GetRequestClient<AttemptStarting>();
    var response = await client.GetResponse<AttemptStartDecision>(new AttemptStarting(jobId, attempt, workerId), Ct);
    Assert.Equal((jobId, attempt), (response.Message.JobId, response.Message.Attempt));
    return response.Message.Verdict;
  }

  private static JobState Instance(JobStateMachineHarness harness, Guid jobId) =>
    harness.Saga.Sagas.Contains(jobId) ?? throw new InvalidOperationException($"Saga {jobId} not found");

  private static List<JobStatusChanged> StatusChanges(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<JobStatusChanged>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  [Fact]
  public async Task Queued_current_attempt_is_given_to_the_asking_worker()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued);
    var updatedAt = harness.Time.GetUtcNow();

    Assert.Equal(AttemptStartVerdict.Start, await AskAsync(harness, jobId));

    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Queued.Name, job.CurrentState);
    Assert.Equal(WorkerId, Assert.Single(job.Attempts).WorkerId);
    Assert.Null(job.Attempts[0].StartedAt);
    Assert.Equal(updatedAt, job.UpdatedAt);
    Assert.Empty(StatusChanges(harness, jobId));
  }

  [Fact]
  public async Task The_same_worker_asking_again_is_answered_start()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued);

    Assert.Equal(AttemptStartVerdict.Start, await AskAsync(harness, jobId));
    Assert.Equal(AttemptStartVerdict.Start, await AskAsync(harness, jobId));
  }

  [Fact]
  public async Task Second_worker_with_a_duplicate_RunJob_is_answered_stale()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued);

    Assert.Equal(AttemptStartVerdict.Start, await AskAsync(harness, jobId));
    Assert.Equal(AttemptStartVerdict.Stale, await AskAsync(harness, jobId, workerId: OtherWorkerId));

    Assert.Equal(WorkerId, Assert.Single(Instance(harness, jobId).Attempts).WorkerId);
  }

  [Fact]
  public async Task Queued_job_with_a_cancel_request_is_answered_canceled()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, configure: job => job.CancelRequestedAt = harness.Time.GetUtcNow());

    Assert.Equal(AttemptStartVerdict.Canceled, await AskAsync(harness, jobId));

    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Queued.Name, job.CurrentState);
    Assert.Null(Assert.Single(job.Attempts).WorkerId);
  }

  [Fact]
  public async Task Canceled_answer_then_JobFinished_canceled_ends_the_job_canceled()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, configure: job => job.CancelRequestedAt = harness.Time.GetUtcNow());

    Assert.Equal(AttemptStartVerdict.Canceled, await AskAsync(harness, jobId));
    await harness.Harness.Bus.Publish(
      new JobFinished(jobId, 1, WorkerId, JobResult.Canceled, ExitCode: null, "Canceled before start.", harness.Time.GetUtcNow()), Ct);

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Canceled));
    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Equal(JobResult.Canceled, attempt.Result);
    Assert.Null(attempt.StartedAt);
  }

  [Fact]
  public async Task Request_for_an_earlier_attempt_is_answered_stale()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 2);

    Assert.Equal(AttemptStartVerdict.Stale, await AskAsync(harness, jobId, attempt: 1));

    Assert.Null(Assert.Single(Instance(harness, jobId).Attempts).WorkerId);
  }

  [Theory]
  [InlineData("scheduled")]
  [InlineData("running")]
  [InlineData("retrying")]
  [InlineData("succeeded")]
  [InlineData("canceled")]
  [InlineData("lost")]
  public async Task Request_outside_queued_is_answered_stale(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state));

    Assert.Equal(AttemptStartVerdict.Stale, await AskAsync(harness, jobId));

    Assert.Equal(state, Instance(harness, jobId).CurrentState);
  }

  [Fact]
  public async Task Request_for_an_unknown_job_is_answered_stale()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();

    Assert.Equal(AttemptStartVerdict.Stale, await AskAsync(harness, Guid.CreateVersion7()));
  }
}
