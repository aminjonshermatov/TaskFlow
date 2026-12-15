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

    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(jobId, attempt.JobId);
    Assert.Equal(1, attempt.Attempt);
    Assert.Null(attempt.WorkerId);
    Assert.Null(attempt.StartedAt);
    Assert.Null(attempt.Result);
  }

  [Fact]
  public async Task JobStarted_in_queued_moves_to_running_and_records_worker_and_start_time()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 1);
    var startedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var consumed = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1, startedAt));

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Running));
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);
    Assert.Null(job.FinishedAt);

    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.Equal(startedAt, attempt.StartedAt);
    Assert.Null(attempt.Result);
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
    Assert.Equal(harness.Time.GetUtcNow(), job.FinishedAt);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);

    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.Equal(result, attempt.Result);
    Assert.Equal(exitCode, attempt.ExitCode);
    Assert.Equal(error, attempt.Error);
    Assert.Equal(finishedAt, attempt.FinishedAt);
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

    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Equal(1, attempt.Attempt);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.NotNull(attempt.StartedAt);
    Assert.Equal(JobResult.Succeeded, attempt.Result);
  }

  [Fact]
  public async Task JobFinished_in_queued_completes_job_and_late_JobStarted_only_records_start_time()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 1);
    var startedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));
    Assert.Null(finished.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Succeeded));
    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.Null(attempt.StartedAt);

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1, startedAt));
    Assert.Null(started.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Succeeded.Name, job.CurrentState);
    attempt = Assert.Single(job.Attempts);
    Assert.Equal(startedAt, attempt.StartedAt);
    Assert.Equal(JobResult.Succeeded, attempt.Result);
  }

  [Fact]
  public async Task Late_JobStarted_with_stale_attempt_in_terminal_state_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Succeeded, attempt: 2);
    var updatedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var consumed = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));

    Assert.Null(consumed.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(updatedAt, job.UpdatedAt);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(2, attempt.Attempt);
    Assert.Null(attempt.StartedAt);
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
    var attempt = Assert.Single(job.Attempts);
    Assert.Null(attempt.WorkerId);
    Assert.Null(attempt.StartedAt);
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
    Assert.Null(Assert.Single(job.Attempts).Result);
  }

  [Theory]
  [InlineData("succeeded")]
  [InlineData("failed")]
  [InlineData("timed_out")]
  public async Task JobDue_and_JobFinished_in_terminal_state_do_not_change_job(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);
    var updatedAt = harness.Time.GetUtcNow();   // Seed sets UpdatedAt to "now"
    harness.Time.Advance(Step);

    var due = await PublishAndWaitAsync(harness, new JobDue(jobId));
    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Failed));

    Assert.Null(due.Exception);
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
      if (attempt > 0)
      {
        job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = attempt });
      }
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

  private static JobStarted Started(Guid jobId, int attempt, DateTimeOffset? startedAt = null) =>
    new(jobId, attempt, WorkerId, startedAt ?? DateTimeOffset.UnixEpoch);

  private static JobFinished Finished(JobStateMachineHarness harness, Guid jobId, int attempt, JobResult result) =>
    new(jobId, attempt, WorkerId, result, ExitCode: 0, Error: null, FinishedAt: harness.Time.GetUtcNow());
}
