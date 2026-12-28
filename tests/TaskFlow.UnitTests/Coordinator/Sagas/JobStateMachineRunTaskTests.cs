using MassTransit;
using MassTransit.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineRunTaskTests
{
  private static readonly Guid RunId = Guid.CreateVersion7();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static Guid Seed(
    JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt = 0, Guid? runId = null,
    Action<JobState>? configure = null)
  {
    var jobId = Guid.CreateVersion7();
    var now = harness.Time.GetUtcNow();
    harness.Seed(jobId, job =>
    {
      job.CurrentState = state(harness.Machine).Name;
      job.Command = "echo hi";
      job.TimeoutSeconds = 60;
      job.CurrentAttempt = attempt;
      job.StartAt = now;
      job.CreatedAt = now;
      job.UpdatedAt = now;
      job.RunId = runId ?? RunId;
      job.TaskKey = "build";
      job.TriggerRule = TriggerRule.AllSuccess;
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

  private static List<JobCompleted> Completed(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<JobCompleted>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  private static List<JobStatusChanged> StatusChanges(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<JobStatusChanged>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  [Fact]
  public async Task UnblockJob_schedules_a_blocked_task_now()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Blocked);
    harness.Time.Advance(TimeSpan.FromMinutes(5));

    await PublishAndWaitAsync(harness, new UnblockJob(jobId));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Scheduled));
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Time.GetUtcNow(), job.DueAt);
    Assert.Equal(harness.Time.GetUtcNow(), job.UpdatedAt);
    Assert.Equal([new JobStatusChanged(jobId, "scheduled", 0, RunId)], StatusChanges(harness, jobId));
    Assert.Empty(Completed(harness, jobId));
  }

  [Fact]
  public async Task UnblockJob_keeps_a_start_time_in_the_future()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var startAt = harness.Time.GetUtcNow() + TimeSpan.FromHours(1);
    var jobId = Seed(harness, m => m.Blocked, configure: job => job.StartAt = startAt);

    await PublishAndWaitAsync(harness, new UnblockJob(jobId));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Scheduled));
    Assert.Equal(startAt, Instance(harness, jobId).DueAt);
  }

  [Fact]
  public async Task SkipJob_marks_a_blocked_task_upstream_failed_and_reports_it_to_the_run()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Blocked);

    await PublishAndWaitAsync(harness, new SkipJob(jobId));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.UpstreamFailed));
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Time.GetUtcNow(), job.FinishedAt);
    Assert.Null(job.DueAt);
    Assert.Empty(job.Attempts);
    Assert.Equal([new JobCompleted(RunId, jobId, "upstream_failed")], Completed(harness, jobId));
  }

  [Fact]
  public async Task Cancel_of_a_blocked_task_cancels_it_at_once()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Blocked);

    await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Canceled));
    Assert.Equal([new JobCompleted(RunId, jobId, "canceled")], Completed(harness, jobId));
    Assert.Empty(harness.Harness.Published.Select<CancelJob>(x => x.Context.Message.JobId == jobId, Ct));
  }

  [Fact]
  public async Task UnblockJob_after_the_task_was_canceled_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Blocked);
    await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    var consumed = await PublishAndWaitAsync(harness, new UnblockJob(jobId));

    Assert.Null(consumed.Exception);
    Assert.Equal("canceled", Instance(harness, jobId).CurrentState);
    Assert.Null(Instance(harness, jobId).DueAt);
  }

  public static TheoryData<string> NotBlocked => ["scheduled", "queued", "running", "retrying", "succeeded", "failed", "canceled", "upstream_failed"];

  [Theory]
  [MemberData(nameof(NotBlocked))]
  public async Task Run_commands_outside_blocked_are_ignored_without_a_fault(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var attempt = state is "queued" or "running" or "retrying" or "succeeded" or "failed" ? 1 : 0;
    var jobId = Seed(harness, m => m.GetState(state), attempt);

    var unblock = await PublishAndWaitAsync(harness, new UnblockJob(jobId));
    var skip = await PublishAndWaitAsync(harness, new SkipJob(jobId));

    Assert.Null(unblock.Exception);
    Assert.Null(skip.Exception);
    Assert.Equal(state, Instance(harness, jobId).CurrentState);
    Assert.Empty(Completed(harness, jobId));
  }

  [Fact]
  public async Task Attempt_events_in_blocked_are_ignored_without_a_fault()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Blocked);
    var now = harness.Time.GetUtcNow();

    var consumed = new[]
    {
      (await PublishAndWaitAsync(harness, new JobDue(jobId))).Exception,
      (await PublishAndWaitAsync(harness, new JobStarted(jobId, 1, "worker-1", now))).Exception,
      (await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, "worker-1", JobResult.Succeeded, 0, null, now))).Exception,
      (await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, "worker-2"))).Exception,
      (await PublishAndWaitAsync(harness, new AttemptOverdue(jobId, 1))).Exception,
    };

    Assert.All(consumed, Assert.Null);
    Assert.Equal("blocked", Instance(harness, jobId).CurrentState);
  }

  [Theory]
  [InlineData(JobResult.Succeeded, "succeeded")]
  [InlineData(JobResult.Failed, "failed")]
  [InlineData(JobResult.TimedOut, "timed_out")]
  [InlineData(JobResult.Canceled, "canceled")]
  public async Task Task_reaching_a_terminal_status_reports_it_to_the_run(JobResult result, string status)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);

    await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, "worker-1", result, 0, null, harness.Time.GetUtcNow()));

    Assert.Equal([new JobCompleted(RunId, jobId, status)], Completed(harness, jobId));
    Assert.Equal(RunId, StatusChanges(harness, jobId).Single().RunId);
  }

  [Fact]
  public async Task Task_going_to_retry_does_not_report_to_the_run()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1, configure: job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
    });

    await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, "worker-1", JobResult.Failed, 1, null, harness.Time.GetUtcNow()));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    Assert.Empty(Completed(harness, jobId));
  }

  [Fact]
  public async Task Standalone_job_does_not_report_to_any_run()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1, configure: job =>
    {
      job.RunId = null;
      job.TaskKey = null;
      job.TriggerRule = null;
    });

    await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, "worker-1", JobResult.Succeeded, 0, null, harness.Time.GetUtcNow()));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Succeeded));
    Assert.Empty(Completed(harness, jobId));
    Assert.Null(StatusChanges(harness, jobId).Single().RunId);
  }
}
