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
  private const string OtherWorkerId = "worker-2";
  private const int BackoffSeconds = 7;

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
  public async Task RunJob_carries_the_template_parameters_of_the_job()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Scheduled, configure: job => job.Params = new() { ["branch"] = "main", ["env"] = "prod" });
    harness.Time.Advance(Step);

    await PublishAndWaitAsync(harness, new JobDue(jobId));

    var runJob = Assert.Single(SentRunJobs(harness, jobId));
    Assert.Equal(
      [new KeyValuePair<string, string>("branch", "main"), new KeyValuePair<string, string>("env", "prod")],
      runJob.Params!.OrderBy(pair => pair.Key, StringComparer.Ordinal));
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
    Assert.Equal((1024, 1500), (attempt.MemoryMiB, attempt.CpuMillis));
    Assert.Null(attempt.Result);
  }

  [Theory]
  [InlineData(JobResult.Succeeded, 0, null, "succeeded")]
  [InlineData(JobResult.Failed, 2, "exit code 2", "failed")]
  [InlineData(JobResult.TimedOut, null, "timeout", "timed_out")]
  [InlineData(JobResult.OutOfMemory, 137, "Out of memory", "out_of_memory")]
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
  [InlineData("out_of_memory")]
  [InlineData("lost")]
  [InlineData("canceled")]
  public async Task JobDue_and_JobFinished_in_terminal_state_do_not_change_job(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);
    var updatedAt = harness.Time.GetUtcNow();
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
    var cancel = await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Null(due.Exception);
    Assert.Null(started.Exception);
    Assert.Null(finished.Exception);
    Assert.Null(cancel.Exception);
    Assert.Null(harness.Saga.Sagas.Contains(jobId));
    Assert.Empty(SentRunJobs(harness, jobId));
    Assert.Empty(PublishedCancelJobs(harness, jobId));
  }

  [Fact]
  public async Task JobFinished_lost_faults_and_keeps_state()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);

    var consumed = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Lost));

    Assert.NotNull(consumed.Exception);
    Assert.Equal(harness.Machine.Running.Name, Instance(harness, jobId).CurrentState);
  }

  [Fact]
  public async Task Out_of_memory_is_never_retried_automatically()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1, job =>
    {
      job.MaxAttempts = 5;
      job.AttemptLimit = 5;
      job.RetryOn = AllRetryReasons;
    });

    await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.OutOfMemory));

    var job = Instance(harness, jobId);
    Assert.Equal("out_of_memory", job.CurrentState);
    Assert.Null(job.DueAt);
    Assert.Equal(harness.Time.GetUtcNow(), job.FinishedAt);
  }

  [Fact]
  public async Task RunJob_carries_the_limits_of_the_job()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Scheduled, attempt: 0, job =>
    {
      job.MemoryMiB = 256;
      job.CpuMillis = 1500;
    });

    await PublishAndWaitAsync(harness, new JobDue(jobId));

    var sent = Assert.Single(SentRunJobs(harness, jobId));
    Assert.Equal((256, 1500), (sent.MemoryMiB, sent.CpuMillis));
  }

  [Theory]
  [InlineData(1, RetryOn.Lost, "OutOfMemory,Failed,TimedOut")]
  [InlineData(2, RetryOn.Failed, "OutOfMemory,TimedOut")]
  [InlineData(2, RetryOn.Failed | RetryOn.TimedOut, "OutOfMemory")]
  public async Task RunJob_holds_the_sandbox_only_for_results_that_end_the_job(int maxAttempts, RetryOn retryOn, string expected)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var held = Seed(harness, m => m.Scheduled, attempt: 0, job =>
    {
      job.HoldMinutes = 15;
      job.MaxAttempts = job.AttemptLimit = maxAttempts;
      job.RetryOn = retryOn;
    });
    var plain = Seed(harness, m => m.Scheduled);

    await PublishAndWaitAsync(harness, new JobDue(held));
    await PublishAndWaitAsync(harness, new JobDue(plain));

    var hold = Assert.Single(SentRunJobs(harness, held)).Hold;
    Assert.NotNull(hold);
    Assert.Equal(15, hold.Minutes);
    Assert.Equal(expected, string.Join(',', hold.Results));
    Assert.Null(Assert.Single(SentRunJobs(harness, plain)).Hold);
  }

  [Fact]
  public async Task Held_sandbox_is_recorded_and_its_release_is_announced()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);
    var until = harness.Time.GetUtcNow().AddMinutes(15);

    await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Failed) with { SandboxHeldUntil = until });

    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Equal((until, null, false), (attempt.SandboxHeldUntil, attempt.SandboxReleasedAt, attempt.SandboxHoldRefused));
    Assert.True(attempt.IsSandboxHeld(harness.Time.GetUtcNow()));
    Assert.False(attempt.IsSandboxHeld(until));

    var releasedAt = harness.Time.GetUtcNow().AddMinutes(1);
    await PublishAndWaitAsync(harness, new AttemptSandboxReleased(jobId, 1, releasedAt));

    Assert.Equal("failed", Instance(harness, jobId).CurrentState);
    Assert.Equal(releasedAt, attempt.SandboxReleasedAt);
    Assert.False(attempt.IsSandboxHeld(harness.Time.GetUtcNow()));
    Assert.Equal(2, PublishedStatusChanges(harness, jobId).Count);
  }

  [Fact]
  public async Task Pause_is_recorded_without_a_new_status_and_an_overtaken_change_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);
    var now = harness.Time.GetUtcNow();
    var paused = new AttemptPauseChanged(jobId, 1, Revision: 1, now, now.AddMinutes(30), PausedSeconds: 0);

    await PublishAndWaitAsync(harness, paused);

    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Equal("running", Instance(harness, jobId).CurrentState);
    Assert.Equal((now, now.AddMinutes(30), 1), (attempt.PausedAt, attempt.PausedUntil, attempt.PauseRevision));

    await PublishAndWaitAsync(harness, new AttemptPauseChanged(jobId, 1, Revision: 4, null, null, PausedSeconds: 90));
    await PublishAndWaitAsync(harness, paused with { Revision = 3 });

    Assert.Equal((null, null, 4, 90), (attempt.PausedAt, attempt.PausedUntil, attempt.PauseRevision, attempt.PausedSeconds));
    Assert.All(PublishedStatusChanges(harness, jobId), change => Assert.Equal(("running", 1), (change.Status, change.Attempt)));
  }

  [Fact]
  public async Task Finished_attempt_is_no_longer_paused_even_if_the_pause_is_reported_later()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);
    var now = harness.Time.GetUtcNow();
    await PublishAndWaitAsync(harness, new AttemptPauseChanged(jobId, 1, Revision: 1, now, now.AddMinutes(30), PausedSeconds: 0));

    await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Failed));
    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Null(attempt.PausedAt);

    await PublishAndWaitAsync(harness, new AttemptPauseChanged(jobId, 1, Revision: 3, now, now.AddMinutes(20), PausedSeconds: 600));
    Assert.Equal((null, null), (attempt.PausedAt, attempt.PausedUntil));
  }

  public static TheoryData<string, RetryOn, bool, bool> RetryMatrix()
  {
    var data = new TheoryData<string, RetryOn, bool, bool>();
    foreach (var state in new[] { "queued", "running" })
    {
      foreach (var reason in new[] { RetryOn.Lost, RetryOn.Failed, RetryOn.TimedOut })
      {
        foreach (var flagSet in new[] { true, false })
        {
          foreach (var attemptsLeft in new[] { true, false })
          {
            data.Add(state, reason, flagSet, attemptsLeft);
          }
        }
      }
    }
    return data;
  }

  [Theory]
  [MemberData(nameof(RetryMatrix))]
  public async Task Failed_attempt_is_retried_only_when_reason_is_in_RetryOn_and_attempts_remain(
    string state, RetryOn reason, bool flagSet, bool attemptsLeft)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1, job =>
    {
      job.MaxAttempts = attemptsLeft ? 2 : 1;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = flagSet ? reason : AllRetryReasons & ~reason;
      job.BackoffSeconds = BackoffSeconds;
    });
    harness.Time.Advance(Step);
    var now = harness.Time.GetUtcNow();

    var exception = await PublishFailureAsync(harness, jobId, attempt: 1, reason);

    Assert.Null(exception);
    var retried = flagSet && attemptsLeft;
    var expectedState = retried ? harness.Machine.Retrying : TerminalStateOf(harness, reason);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, _ => expectedState));

    var job = Instance(harness, jobId);
    Assert.Equal(expectedState.Name, job.CurrentState);
    Assert.Equal(1, job.CurrentAttempt);
    Assert.Equal(now, job.UpdatedAt);
    Assert.Equal(retried ? now + TimeSpan.FromSeconds(BackoffSeconds) : null, job.DueAt);
    Assert.Equal(retried ? null : now, job.FinishedAt);
    Assert.Empty(SentRunJobs(harness, jobId));

    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(ResultOf(reason), attempt.Result);
    if (reason == RetryOn.Lost)
    {
      Assert.Null(attempt.WorkerId);
      Assert.Contains(OtherWorkerId, attempt.Error);
    }
    else
    {
      Assert.Equal(WorkerId, attempt.WorkerId);
    }
  }

  [Fact]
  public async Task Max_attempts_3_issues_exactly_three_attempts_then_fails()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Scheduled, configure: job =>
    {
      job.MaxAttempts = 3;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
    });

    for (var n = 1; n <= 3; n++)
    {
      Assert.Null((await PublishAndWaitAsync(harness, new JobDue(jobId))).Exception);
      Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Queued));
      Assert.Equal(n, Instance(harness, jobId).CurrentAttempt);

      Assert.Null((await PublishAndWaitAsync(harness, Finished(harness, jobId, n, JobResult.Failed))).Exception);
      Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => n < 3 ? m.Retrying : m.Failed));
    }

    Assert.Equal([1, 2, 3], SentRunJobs(harness, jobId).Select(r => r.Attempt));
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Failed.Name, job.CurrentState);
    Assert.Equal([1, 2, 3], job.Attempts.Select(a => a.Attempt));
    Assert.All(job.Attempts, a => Assert.Equal(JobResult.Failed, a.Result));
    Assert.NotNull(job.FinishedAt);
  }

  [Fact]
  public async Task JobDue_in_retrying_issues_next_attempt_and_duplicate_JobDue_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Retrying, attempt: 1, job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
      job.Attempts[0].Result = JobResult.Failed;
    });
    harness.Time.Advance(Step);

    var due = await PublishAndWaitAsync(harness, new JobDue(jobId));

    Assert.Null(due.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Queued));

    var job = Instance(harness, jobId);
    Assert.Equal(2, job.CurrentAttempt);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);
    Assert.Null(job.FinishedAt);
    Assert.Collection(job.Attempts,
      first =>
      {
        Assert.Equal(1, first.Attempt);
        Assert.Equal(JobResult.Failed, first.Result);
      },
      second =>
      {
        Assert.Equal(2, second.Attempt);
        Assert.Null(second.Result);
      });

    var duplicate = await PublishAndWaitAsync(harness, new JobDue(jobId));

    Assert.Null(duplicate.Exception);
    Assert.Equal(2, Instance(harness, jobId).Attempts.Count);
    var runJob = Assert.Single(SentRunJobs(harness, jobId));
    Assert.Equal(new RunJob(jobId, 2, Command, TimeoutSeconds), runJob);
  }

  [Theory]
  [InlineData(1, "lost")]
  [InlineData(2, "retrying")]
  public async Task AttemptLost_then_late_JobFinished_keeps_lost_result(int maxAttempts, string expectedState)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1, job =>
    {
      job.MaxAttempts = maxAttempts;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
    });

    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));
    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));

    Assert.Null(lost.Exception);
    Assert.Null(finished.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(expectedState, job.CurrentState);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(JobResult.Lost, attempt.Result);
    Assert.Null(attempt.WorkerId);
    Assert.Null(attempt.ExitCode);
    Assert.Null(attempt.FinishedAt);
  }

  [Theory]
  [InlineData(1, "failed")]
  [InlineData(2, "retrying")]
  public async Task JobFinished_then_late_AttemptLost_keeps_finished_result(int maxAttempts, string expectedState)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1, job =>
    {
      job.MaxAttempts = maxAttempts;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
    });
    var failed = new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 3, "exit code 3", harness.Time.GetUtcNow());

    var finished = await PublishAndWaitAsync(harness, failed);
    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));

    Assert.Null(finished.Exception);
    Assert.Null(lost.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(expectedState, job.CurrentState);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(JobResult.Failed, attempt.Result);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.Equal(3, attempt.ExitCode);
    Assert.Equal("exit code 3", attempt.Error);
  }

  [Fact]
  public async Task AttemptLost_after_JobFinished_succeeded_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1, job => job.RetryOn = AllRetryReasons);

    await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));
    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));

    Assert.Null(lost.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Succeeded.Name, job.CurrentState);
    Assert.Equal(JobResult.Succeeded, Assert.Single(job.Attempts).Result);
  }

  [Fact]
  public async Task Late_JobStarted_in_retrying_records_start_time_and_keeps_state()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var dueAt = harness.Time.GetUtcNow().AddSeconds(BackoffSeconds);
    var jobId = Seed(harness, m => m.Retrying, attempt: 1, job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.DueAt = dueAt;
      job.Attempts[0].Result = JobResult.Lost;
    });
    var startedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1, startedAt));

    Assert.Null(started.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Retrying.Name, job.CurrentState);
    Assert.Equal(dueAt, job.DueAt);
    Assert.Equal(1, job.CurrentAttempt);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(startedAt, attempt.StartedAt);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.Equal(JobResult.Lost, attempt.Result);
  }

  [Fact]
  public async Task Late_JobStarted_in_lost_records_start_time_and_keeps_state()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Lost, attempt: 1, job => job.Attempts[0].Result = JobResult.Lost);
    var startedAt = harness.Time.GetUtcNow();

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1, startedAt));

    Assert.Null(started.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Lost.Name, job.CurrentState);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(startedAt, attempt.StartedAt);
    Assert.Equal(JobResult.Lost, attempt.Result);
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task Events_of_previous_attempt_are_ignored_after_next_attempt_is_issued(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 2, job =>
    {
      job.MaxAttempts = 3;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
      job.Attempts.Insert(0, new JobAttempt { JobId = job.CorrelationId, Attempt = 1, Result = JobResult.Lost });
    });
    var updatedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    var failed = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Failed));
    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));

    Assert.Null(started.Exception);
    Assert.Null(failed.Exception);
    Assert.Null(lost.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Equal(2, job.CurrentAttempt);
    Assert.Equal(updatedAt, job.UpdatedAt);
    Assert.Null(job.DueAt);
    Assert.Collection(job.Attempts,
      first =>
      {
        Assert.Equal(JobResult.Lost, first.Result);
        Assert.Null(first.StartedAt);
      },
      second =>
      {
        Assert.Null(second.Result);
        Assert.Null(second.StartedAt);
      });
  }

  [Theory]
  [InlineData("scheduled")]
  [InlineData("succeeded")]
  [InlineData("failed")]
  [InlineData("timed_out")]
  [InlineData("out_of_memory")]
  [InlineData("lost")]
  [InlineData("canceled")]
  public async Task AttemptLost_outside_queued_and_running_is_ignored(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: state == "scheduled" ? 0 : 1,
      job => job.RetryOn = AllRetryReasons);
    var updatedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));

    Assert.Null(lost.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Equal(updatedAt, job.UpdatedAt);
    Assert.Null(job.DueAt);
  }

  [Fact]
  public async Task AttemptLost_for_unknown_job_is_discarded()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Guid.CreateVersion7();

    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));

    Assert.Null(lost.Exception);
    Assert.Null(harness.Saga.Sagas.Contains(jobId));
  }

  [Theory]
  [InlineData("scheduled")]
  [InlineData("retrying")]
  public async Task CancelJobRequested_in_pending_state_cancels_job_and_late_JobDue_issues_no_attempt(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var attemptsBefore = state == "scheduled" ? 0 : 1;
    var jobId = Seed(harness, m => m.GetState(state), attempt: attemptsBefore, job =>
    {
      job.MaxAttempts = 3;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
      job.DueAt = harness.Time.GetUtcNow().AddSeconds(BackoffSeconds);
      job.Attempts.ForEach(a => a.Result = JobResult.Failed);
    });
    harness.Time.Advance(Step);
    var now = harness.Time.GetUtcNow();

    var cancel = await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Null(cancel.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Canceled));
    var job = Instance(harness, jobId);
    Assert.Null(job.DueAt);
    Assert.Equal(now, job.FinishedAt);
    Assert.Equal(now, job.UpdatedAt);

    harness.Time.Advance(Step);
    var due = await PublishAndWaitAsync(harness, new JobDue(jobId));

    Assert.Null(due.Exception);
    job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Canceled.Name, job.CurrentState);
    Assert.Equal(now, job.UpdatedAt);
    Assert.Equal(attemptsBefore, job.CurrentAttempt);
    Assert.Equal(attemptsBefore, job.Attempts.Count);
    Assert.All(job.Attempts, a => Assert.Equal(JobResult.Failed, a.Result));
    Assert.Empty(SentRunJobs(harness, jobId));
    Assert.Empty(PublishedCancelJobs(harness, jobId));
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task CancelJobRequested_in_active_state_publishes_CancelJob_on_every_request_and_keeps_state(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);
    harness.Time.Advance(Step);
    var requestedAt = harness.Time.GetUtcNow();

    var first = await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Null(first.Exception);
    Assert.True(await harness.Harness.Published.Any<CancelJob>(x => x.Context.Message.JobId == jobId, Ct));
    var job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Equal(requestedAt, job.CancelRequestedAt);
    Assert.Equal(requestedAt, job.UpdatedAt);
    Assert.Null(job.FinishedAt);

    harness.Time.Advance(Step);
    var second = await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Null(second.Exception);
    Assert.Equal(2, PublishedCancelJobs(harness, jobId).Count);
    job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Equal(requestedAt, job.CancelRequestedAt);
    Assert.Equal(requestedAt, job.UpdatedAt);
    Assert.Null(Assert.Single(job.Attempts).Result);
    Assert.Empty(SentRunJobs(harness, jobId));
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task JobFinished_canceled_moves_to_canceled_and_records_result(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1, job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
      job.CancelRequestedAt = harness.Time.GetUtcNow();
    });
    var finishedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var consumed = await PublishAndWaitAsync(harness,
      new JobFinished(jobId, 1, WorkerId, JobResult.Canceled, null, "canceled", finishedAt));

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Canceled));
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Time.GetUtcNow(), job.FinishedAt);
    Assert.Null(job.DueAt);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(JobResult.Canceled, attempt.Result);
    Assert.Equal(WorkerId, attempt.WorkerId);
    Assert.Equal(finishedAt, attempt.FinishedAt);
    Assert.Empty(SentRunJobs(harness, jobId));
  }

  [Fact]
  public async Task JobFinished_canceled_with_stale_attempt_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 2, job => job.CancelRequestedAt = harness.Time.GetUtcNow());

    var consumed = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Canceled));

    Assert.Null(consumed.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Running.Name, job.CurrentState);
    Assert.Null(job.FinishedAt);
    Assert.Null(Assert.Single(job.Attempts).Result);
  }

  [Theory]
  [InlineData("queued", RetryOn.Failed)]
  [InlineData("queued", RetryOn.TimedOut)]
  [InlineData("queued", RetryOn.Lost)]
  [InlineData("running", RetryOn.Failed)]
  [InlineData("running", RetryOn.TimedOut)]
  [InlineData("running", RetryOn.Lost)]
  public async Task Failure_after_cancel_request_moves_to_canceled_instead_of_retry_and_keeps_attempt_result(
    string state, RetryOn reason)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1, job =>
    {
      job.MaxAttempts = 3;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
      job.BackoffSeconds = BackoffSeconds;
      job.CancelRequestedAt = harness.Time.GetUtcNow();
    });
    harness.Time.Advance(Step);
    var now = harness.Time.GetUtcNow();

    var exception = await PublishFailureAsync(harness, jobId, attempt: 1, reason);

    Assert.Null(exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Canceled));
    var job = Instance(harness, jobId);
    Assert.Null(job.DueAt);
    Assert.Equal(now, job.FinishedAt);
    Assert.Equal(1, job.CurrentAttempt);
    Assert.Equal(ResultOf(reason), Assert.Single(job.Attempts).Result);
    Assert.Empty(SentRunJobs(harness, jobId));
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task JobFinished_succeeded_after_cancel_request_moves_to_succeeded(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1,
      job => job.CancelRequestedAt = harness.Time.GetUtcNow());

    var consumed = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Succeeded));
    Assert.Equal(JobResult.Succeeded, Assert.Single(Instance(harness, jobId).Attempts).Result);
  }

  [Theory]
  [InlineData("queued", "running")]
  [InlineData("running", "running")]
  public async Task JobStarted_after_cancel_request_publishes_CancelJob_again(string state, string expectedState)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);

    await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));
    Assert.True(await harness.Harness.Published.Any<CancelJob>(x => x.Context.Message.JobId == jobId, Ct));

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));

    Assert.Null(started.Exception);
    Assert.Equal(2, PublishedCancelJobs(harness, jobId).Count);
    var job = Instance(harness, jobId);
    Assert.Equal(expectedState, job.CurrentState);
    Assert.Equal(WorkerId, Assert.Single(job.Attempts).WorkerId);
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("running")]
  public async Task JobStarted_without_cancel_request_does_not_publish_CancelJob(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));

    Assert.Null(started.Exception);
    Assert.Empty(PublishedCancelJobs(harness, jobId));
  }

  [Fact]
  public async Task Late_events_in_canceled_do_not_change_job_and_JobStarted_only_records_start_time()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Canceled, attempt: 1, job =>
    {
      job.MaxAttempts = 3;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = AllRetryReasons;
      job.CancelRequestedAt = harness.Time.GetUtcNow();
      job.FinishedAt = harness.Time.GetUtcNow();
      job.Attempts[0].Result = JobResult.Canceled;
    });
    var updatedAt = harness.Time.GetUtcNow();
    var startedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var due = await PublishAndWaitAsync(harness, new JobDue(jobId));
    var finished = await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Failed));
    var lost = await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, OtherWorkerId));
    var cancel = await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Null(due.Exception);
    Assert.Null(finished.Exception);
    Assert.Null(lost.Exception);
    Assert.Null(cancel.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Canceled.Name, job.CurrentState);
    Assert.Equal(updatedAt, job.UpdatedAt);
    Assert.Equal(1, job.CurrentAttempt);
    Assert.Equal(JobResult.Canceled, Assert.Single(job.Attempts).Result);

    var started = await PublishAndWaitAsync(harness, Started(jobId, attempt: 1, startedAt));

    Assert.Null(started.Exception);
    job = Instance(harness, jobId);
    Assert.Equal(harness.Machine.Canceled.Name, job.CurrentState);
    var attempt = Assert.Single(job.Attempts);
    Assert.Equal(startedAt, attempt.StartedAt);
    Assert.Equal(JobResult.Canceled, attempt.Result);
    Assert.Empty(SentRunJobs(harness, jobId));
    Assert.Empty(PublishedCancelJobs(harness, jobId));
  }

  [Theory]
  [InlineData("succeeded")]
  [InlineData("failed")]
  [InlineData("timed_out")]
  [InlineData("out_of_memory")]
  [InlineData("lost")]
  public async Task CancelJobRequested_in_terminal_state_is_ignored(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(state), attempt: 1);
    var updatedAt = harness.Time.GetUtcNow();
    harness.Time.Advance(Step);

    var cancel = await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Null(cancel.Exception);
    var job = Instance(harness, jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Equal(updatedAt, job.UpdatedAt);
    Assert.Null(job.CancelRequestedAt);
    Assert.Empty(PublishedCancelJobs(harness, jobId));
  }

  private sealed record StatusCase(
    Func<JobStateMachine, State> State, int Attempt, Action<JobState>? Configure, Func<Guid, JobStateMachineHarness, object> Event);

  private static readonly Dictionary<string, (StatusCase Case, string Status, int Attempt)> StatusTransitions = new()
  {
    ["scheduled -JobDue-> queued"] = (new(m => m.Scheduled, 0, null, (id, _) => new JobDue(id)), "queued", 1),
    ["retrying -JobDue-> queued"] = (new(m => m.Retrying, 1,
      j => { j.MaxAttempts = 2; j.AttemptLimit = 2; j.RetryOn = RetryOn.Failed; j.Attempts[0].Result = JobResult.Failed; },
      (id, _) => new JobDue(id)), "queued", 2),
    ["queued -JobStarted-> running"] = (new(m => m.Queued, 1, null, (id, _) => Started(id, attempt: 1)), "running", 1),
    ["queued -JobFinished-> succeeded"] = (new(m => m.Queued, 1, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.Succeeded)), "succeeded", 1),
    ["running -JobFinished-> succeeded"] = (new(m => m.Running, 1, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.Succeeded)), "succeeded", 1),
    ["running -JobFinished-> failed"] = (new(m => m.Running, 1, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.Failed)), "failed", 1),
    ["running -JobFinished-> timed_out"] = (new(m => m.Running, 1, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.TimedOut)), "timed_out", 1),
    ["queued -JobFinished-> out_of_memory"] = (new(m => m.Queued, 1, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.OutOfMemory)), "out_of_memory", 1),
    ["running -JobFinished(out_of_memory) after cancel-> canceled"] = (new(m => m.Running, 1,
      j => j.CancelRequestedAt = DateTimeOffset.UnixEpoch,
      (id, h) => Finished(h, id, attempt: 1, JobResult.OutOfMemory)), "canceled", 1),
    ["running -AttemptLost-> lost"] = (new(m => m.Running, 1, null, (id, _) => new AttemptLost(id, 1, OtherWorkerId)), "lost", 1),
    ["running -JobFinished-> retrying"] = (new(m => m.Running, 1,
      j => { j.MaxAttempts = 2; j.AttemptLimit = 2; j.RetryOn = RetryOn.Failed; },
      (id, h) => Finished(h, id, attempt: 1, JobResult.Failed)), "retrying", 1),
    ["scheduled -CancelJobRequested-> canceled"] = (new(m => m.Scheduled, 0, null, (id, _) => new CancelJobRequested(id)), "canceled", 0),
    ["retrying -CancelJobRequested-> canceled"] = (new(m => m.Retrying, 1,
      j => j.Attempts[0].Result = JobResult.Failed, (id, _) => new CancelJobRequested(id)), "canceled", 1),
    ["running -JobFinished-> canceled"] = (new(m => m.Running, 1, j => j.CancelRequestedAt = DateTimeOffset.UnixEpoch,
      (id, h) => Finished(h, id, attempt: 1, JobResult.Canceled)), "canceled", 1),
    ["running -JobFinished(failed) after cancel-> canceled"] = (new(m => m.Running, 1,
      j => { j.MaxAttempts = 2; j.AttemptLimit = 2; j.RetryOn = RetryOn.Failed; j.CancelRequestedAt = DateTimeOffset.UnixEpoch; },
      (id, h) => Finished(h, id, attempt: 1, JobResult.Failed)), "canceled", 1),
  };

  public static TheoryData<string> StatusTransitionCases() => [.. StatusTransitions.Keys];

  [Theory]
  [MemberData(nameof(StatusTransitionCases))]
  public async Task Status_transition_publishes_exactly_one_JobStatusChanged(string transition)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var (@case, expectedStatus, expectedAttempt) = StatusTransitions[transition];
    var jobId = Seed(harness, @case.State, @case.Attempt, @case.Configure);

    var exception = await PublishObjectAndWaitAsync(harness, @case.Event(jobId, harness));

    Assert.Null(exception);
    Assert.Equal(expectedStatus, Instance(harness, jobId).CurrentState);
    var changed = Assert.Single(PublishedStatusChanges(harness, jobId));
    Assert.Equal(new JobStatusChanged(jobId, expectedStatus, expectedAttempt), changed);
  }

  private static readonly Dictionary<string, StatusCase> NonTransitions = new()
  {
    ["duplicate JobStarted in running"] = new(m => m.Running, 1, null, (id, _) => Started(id, attempt: 1)),
    ["late JobStarted in retrying"] = new(m => m.Retrying, 1, null, (id, _) => Started(id, attempt: 1)),
    ["late JobStarted in succeeded"] = new(m => m.Succeeded, 1, null, (id, _) => Started(id, attempt: 1)),
    ["stale JobStarted in queued"] = new(m => m.Queued, 2, null, (id, _) => Started(id, attempt: 1)),
    ["duplicate JobDue in queued"] = new(m => m.Queued, 1, null, (id, _) => new JobDue(id)),
    ["stale JobFinished in running"] = new(m => m.Running, 2, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.Failed)),
    ["JobFinished in retrying"] = new(m => m.Retrying, 1, null,
      (id, h) => Finished(h, id, attempt: 1, JobResult.Succeeded)),
    ["CancelJobRequested in queued"] = new(m => m.Queued, 1, null, (id, _) => new CancelJobRequested(id)),
    ["CancelJobRequested in running"] = new(m => m.Running, 1, null, (id, _) => new CancelJobRequested(id)),
    ["CancelJobRequested in failed"] = new(m => m.Failed, 1, null, (id, _) => new CancelJobRequested(id)),
    ["JobDue in canceled"] = new(m => m.Canceled, 1, null, (id, _) => new JobDue(id)),
    ["AttemptLost in canceled"] = new(m => m.Canceled, 1, null, (id, _) => new AttemptLost(id, 1, OtherWorkerId)),
    ["JobFinished in lost"] = new(m => m.Lost, 1, null, (id, h) => Finished(h, id, attempt: 1, JobResult.Succeeded)),
  };

  public static TheoryData<string> NonTransitionCases() => [.. NonTransitions.Keys];

  [Theory]
  [MemberData(nameof(NonTransitionCases))]
  public async Task Event_without_status_change_publishes_no_JobStatusChanged(string @event)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var @case = NonTransitions[@event];
    var jobId = Seed(harness, @case.State, @case.Attempt, @case.Configure);
    var stateBefore = @case.State(harness.Machine).Name;

    var exception = await PublishObjectAndWaitAsync(harness, @case.Event(jobId, harness));

    Assert.Null(exception);
    Assert.Equal(stateBefore, Instance(harness, jobId).CurrentState);
    Assert.Empty(PublishedStatusChanges(harness, jobId));
  }

  [Fact]
  public async Task Happy_path_publishes_one_JobStatusChanged_per_status()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Scheduled);

    await PublishAndWaitAsync(harness, new JobDue(jobId));
    await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    await PublishAndWaitAsync(harness, Started(jobId, attempt: 1));
    await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt: 1, JobResult.Succeeded));

    Assert.Equal(
      [
        new JobStatusChanged(jobId, "queued", 1),
        new JobStatusChanged(jobId, "running", 1),
        new JobStatusChanged(jobId, "succeeded", 1),
      ],
      PublishedStatusChanges(harness, jobId));
  }

  private const RetryOn AllRetryReasons = RetryOn.Lost | RetryOn.Failed | RetryOn.TimedOut;

  private static async Task<Exception?> PublishFailureAsync(
    JobStateMachineHarness harness, Guid jobId, int attempt, RetryOn reason) => reason switch
    {
      RetryOn.Lost => (await PublishAndWaitAsync(harness, new AttemptLost(jobId, attempt, OtherWorkerId))).Exception,
      RetryOn.Failed => (await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt, JobResult.Failed))).Exception,
      RetryOn.TimedOut => (await PublishAndWaitAsync(harness, Finished(harness, jobId, attempt, JobResult.TimedOut))).Exception,
      _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

  private static JobResult ResultOf(RetryOn reason) => reason switch
  {
    RetryOn.Lost => JobResult.Lost,
    RetryOn.Failed => JobResult.Failed,
    RetryOn.TimedOut => JobResult.TimedOut,
    _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
  };

  private static State TerminalStateOf(JobStateMachineHarness harness, RetryOn reason) => reason switch
  {
    RetryOn.Lost => harness.Machine.Lost,
    RetryOn.Failed => harness.Machine.Failed,
    RetryOn.TimedOut => harness.Machine.TimedOut,
    _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
  };

  private static Guid Seed(
    JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt = 0, Action<JobState>? configure = null)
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
      configure?.Invoke(job);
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

  private static async Task<Exception?> PublishObjectAndWaitAsync(JobStateMachineHarness harness, object message) =>
    message switch
    {
      JobDue m => (await PublishAndWaitAsync(harness, m)).Exception,
      JobStarted m => (await PublishAndWaitAsync(harness, m)).Exception,
      JobFinished m => (await PublishAndWaitAsync(harness, m)).Exception,
      AttemptLost m => (await PublishAndWaitAsync(harness, m)).Exception,
      CancelJobRequested m => (await PublishAndWaitAsync(harness, m)).Exception,
      _ => throw new ArgumentOutOfRangeException(nameof(message), message.GetType(), null),
    };

  private static List<JobStatusChanged> PublishedStatusChanges(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<JobStatusChanged>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  private static List<CancelJob> PublishedCancelJobs(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<CancelJob>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  private static JobStarted Started(Guid jobId, int attempt, DateTimeOffset? startedAt = null) =>
    new(jobId, attempt, WorkerId, startedAt ?? DateTimeOffset.UnixEpoch, MemoryMiB: 1024, CpuMillis: 1500);

  private static JobFinished Finished(JobStateMachineHarness harness, Guid jobId, int attempt, JobResult result) =>
    new(jobId, attempt, WorkerId, result, ExitCode: 0, Error: null, FinishedAt: harness.Time.GetUtcNow());
}
