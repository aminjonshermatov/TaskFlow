using MassTransit;
using MassTransit.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineTests
{
  private const string Command = "ls -la";
  private const int TimeoutSeconds = 33;
  private const string WorkerId = "worker-1";

  private static readonly TimeSpan Step = TimeSpan.FromSeconds(5);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task JobDue_in_scheduled_sends_RunJob_and_moves_to_queued()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Scheduled);
    harness.Time.Advance(Step);

    var consumed = await PublishAndWaitAsync(harness, new JobDue(jobId));

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Queued));
    var runJob = Assert.Single(SentRunJobs(harness, jobId));
    Assert.Equal(new RunJob(jobId, 1, Command, TimeoutSeconds), runJob);

    var job = Instance(harness, jobId);
    Assert.Equal(1, job.CurrentAttempt);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);
  }

  [Fact]
  public async Task JobStarted_in_queued_moves_to_running_and_records_worker()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 1);
    harness.Time.Advance(Step);

    var consumed = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Running));
    var job = Instance(harness, jobId);
    Assert.Equal(WorkerId, job.WorkerId);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);
  }

  [Theory]
  [InlineData(JobResult.Succeeded, 0, null, "succeeded")]
  [InlineData(JobResult.Failed, 2, "exit code 2", "failed")]
  [InlineData(JobResult.TimedOut, null, "timeout", "timed_out")]
  public async Task JobFinished_in_running_moves_to_terminal_state_and_records_result(
    JobResult result, int? exitCode, string? error, string expectedState)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);
    var finishedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var consumed = await PublishAndWaitAsync(harness,
      new JobFinished(jobId, 1, WorkerId, result, exitCode, error, finishedAt));

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.GetState(expectedState)));
    var job = Instance(harness, jobId);
    Assert.Equal(expectedState, job.CurrentState);
    Assert.Equal(WorkerId, job.WorkerId);
    Assert.Equal(exitCode, job.ExitCode);
    Assert.Equal(error, job.Error);
    Assert.Equal(finishedAt, job.FinishedAt);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);
  }

  [Fact]
  public async Task Happy_path_goes_scheduled_queued_running_succeeded()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Scheduled);

    await PublishAndWaitAsync(harness, new JobDue(jobId));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Queued));

    await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Running));

    await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Succeeded));

    Assert.False(await harness.Harness.Consumed.Any(x => x.Exception is not null, Ct));
    Assert.Single(SentRunJobs(harness, jobId));
  }

  [Fact]
  public async Task JobFinished_in_queued_completes_job_and_late_JobStarted_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 1);

    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));
    Assert.Null(finished.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Succeeded));
    Assert.Equal(WorkerId, Instance(harness, jobId).WorkerId);

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    Assert.Null(started.Exception);
    Assert.Equal(harness.Machine.Succeeded.Name, Instance(harness, jobId).CurrentState);
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task Duplicate_JobDue_does_not_send_another_RunJob(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);

    var consumed = await PublishAndWaitAsync(harness, new JobDue(jobId));

    Assert.Null(consumed.Exception);
    Assert.Empty(SentRunJobs(harness, jobId));
    Assert.Equal(state, Instance(harness, jobId).CurrentState);
  }

  [Fact]
  public async Task JobStarted_with_stale_attempt_does_not_change_state()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 2);

    var consumed = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));

    Assert.Null(consumed.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Queued.Name, job.CurrentState);
    Assert.Null(job.WorkerId);
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task JobFinished_with_stale_attempt_does_not_change_state(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 2);

    var consumed = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));

    Assert.Null(consumed.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Null(job.FinishedAt);
  }

  [Theory]
  [InlineData("succeeded")]
  [InlineData("failed")]
  [InlineData("timed_out")]
  public async Task Events_in_terminal_state_do_not_change_job(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);
    var updatedAt = harness.Time.GetUtcNow();   // Seed sets UpdatedAt to "now"
    harness.Time.Advance(Step);

    var due = await PublishAndWaitAsync(harness, new JobDue(jobId));
    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Failed));

    Assert.Null(due.Exception);
    Assert.Null(started.Exception);
    Assert.Null(finished.Exception);
    Assert.Empty(SentRunJobs(harness, jobId));
    var job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Equal(updatedAt, job.UpdatedAt);
    Assert.Null(job.FinishedAt);
  }

  [Fact]
  public async Task Events_for_unknown_job_are_discarded()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Guid.CreateVersion7();

    var due = await PublishAndWaitAsync(harness, new JobDue(jobId));
    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));

    Assert.Null(due.Exception);
    Assert.Null(started.Exception);
    Assert.Null(finished.Exception);
    Assert.Null(harness.Saga.Sagas.Contains(jobId));
    Assert.Empty(SentRunJobs(harness, jobId));
  }

  [Theory]
  [InlineData(JobResult.Canceled)]
  [InlineData(JobResult.Lost)]
  public async Task JobFinished_with_unsupported_result_faults_and_keeps_state(JobResult result)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);

    var consumed = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, result));

    Assert.NotNull(consumed.Exception);
    Assert.Equal(harness.Machine.Running.Name, Instance(harness, jobId).CurrentState);
  }

  private static Guid Seed(JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt = 0)
  {
    var jobId = Guid.CreateVersion7();
    var stateName = state(harness.Machine).Name;
    var now = harness.Time.GetUtcNow();

    harness.Seed(jobId, job =>
    {
      job.CurrentState = stateName;
      job.Command = Command;
      job.TimeoutSeconds = TimeoutSeconds;
      job.CurrentAttempt = attempt;
      job.CreatedAt = now;
      job.UpdatedAt = now;
    });
    return jobId;
  }

  private static async Task<IReceivedMessage<T>> PublishAndWaitAsync<T>(JobStateMachineHarness harness, T message)
    where T : class
  {
    var messageId = NewId.NextGuid();
    await harness.Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);

    Assert.True(await harness.Harness.Consumed.Any<T>(x => x.Context.MessageId == messageId, Ct));
    return harness.Harness.Consumed.Select<T>(x => x.Context.MessageId == messageId, Ct).First();
  }

  private static JobState Instance(JobStateMachineHarness harness, Guid jobId) =>
    harness.Saga.Sagas.Contains(jobId) ?? throw new InvalidOperationException($"Saga {jobId} not found");

  private static List<RunJob> SentRunJobs(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Sent.Select<RunJob>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  private static JobStarted Started(Guid jobId, int attempt) =>
    new(jobId, attempt, WorkerId, DateTimeOffset.UnixEpoch);

  private static JobFinished Finished(JobStateMachineHarness harness, Guid jobId, int attempt, JobResult result) =>
    new(jobId, attempt, WorkerId, result, ExitCode: 0, Error: null, FinishedAt: harness.Time.GetUtcNow());
}
