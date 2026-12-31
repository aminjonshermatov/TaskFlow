using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineManualRetryTests
{
  private const string WorkerId = "worker-1";

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static Guid Seed(
    JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt, Action<JobState>? configure = null)
  {
    var jobId = Guid.CreateVersion7();
    var now = harness.Time.GetUtcNow();
    harness.Seed(jobId, job =>
    {
      job.CurrentState = state(harness.Machine).Name;
      job.Command = "exit 1";
      job.TimeoutSeconds = 60;
      job.MaxAttempts = 1;
      job.AttemptLimit = 1;
      job.RetryOn = RetryOn.Lost;
      job.CurrentAttempt = attempt;
      job.StartAt = now;
      job.CreatedAt = now;
      job.UpdatedAt = now;
      job.FinishedAt = JobStatus.Terminal.Contains(job.CurrentState) ? now : null;
      for (var n = 1; n <= attempt; n++)
      {
        job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = n, Result = JobResult.Failed });
      }
      configure?.Invoke(job);
    });
    return jobId;
  }

  private static async Task PublishAndWaitAsync<T>(JobStateMachineHarness harness, T message)
    where T : class
  {
    var messageId = NewId.NextGuid();
    await harness.Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await harness.Harness.Consumed.Any<T>(x => x.Context.MessageId == messageId, Ct));
  }

  private static JobState Instance(JobStateMachineHarness harness, Guid jobId) =>
    harness.Saga.Sagas.Contains(jobId) ?? throw new InvalidOperationException($"Saga {jobId} not found");

  private static List<JobStatusChanged> StatusChanges(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<JobStatusChanged>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  private static JobFinished Failed(Guid jobId, int attempt, DateTimeOffset at) =>
    new(jobId, attempt, WorkerId, JobResult.Failed, 1, null, at);

  [Theory]
  [InlineData(true, true, false)]
  [InlineData(true, false, false)]
  [InlineData(false, true, false)]
  [InlineData(false, true, true)]
  public async Task Reopening_a_job_releases_its_held_sandbox(bool expected, bool manualRetry, bool released)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var now = harness.Time.GetUtcNow();
    var jobId = Seed(harness, m => m.Failed, attempt: 1, job =>
    {
      job.Attempts[0].SandboxHeldUntil = expected || released ? now.AddMinutes(5) : null;
      job.Attempts[0].SandboxReleasedAt = released ? now : null;
    });

    if (manualRetry)
    {
      await PublishAndWaitAsync(harness, new RetryJob(jobId, 1));
    }
    else
    {
      await PublishAndWaitAsync(harness, new ResetJob(jobId, Start: true));
    }

    var releases = harness.Harness.Published.Select<ReleaseSandbox>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message);
    Assert.Equal(expected ? [new ReleaseSandbox(jobId, 1)] : [], releases);
  }

  [Theory]
  [InlineData(JobStatus.Failed)]
  [InlineData(JobStatus.TimedOut)]
  [InlineData(JobStatus.OutOfMemory)]
  [InlineData(JobStatus.Lost)]
  public async Task RetryJob_reopens_a_failed_job_for_exactly_one_more_attempt(string status)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var retries = new MetricCollector<long>(harness.Meters, OtelConstants.TaskFlow, JobMetrics.ManualRetriesName);
    var jobId = Seed(harness, m => m.GetState(status), attempt: 2, job =>
    {
      job.MaxAttempts = 5;
      job.AttemptLimit = 2;
      job.RetryOn = RetryOn.Failed | RetryOn.Lost | RetryOn.TimedOut;
    });
    harness.Time.Advance(TimeSpan.FromMinutes(1));

    await PublishAndWaitAsync(harness, new RetryJob(jobId, 2));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    var job = Instance(harness, jobId);
    Assert.Equal((3, 1, 2), (job.AttemptLimit, job.Reopens, job.CurrentAttempt));
    Assert.Null(job.FinishedAt);
    Assert.Equal(harness.Time.GetUtcNow(), job.DueAt);
    var retried = Assert.Single(retries.GetMeasurementSnapshot());
    Assert.Equal((status, 1L), ((string)retried.Tags[JobMetrics.StatusTag]!, retried.Value));

    await PublishAndWaitAsync(harness, new JobDue(jobId));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Queued));
    Assert.Equal(3, Instance(harness, jobId).CurrentAttempt);

    await PublishAndWaitAsync(harness, Failed(jobId, 3, harness.Time.GetUtcNow()));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Failed));
    Assert.Equal(3, Instance(harness, jobId).Attempts.Count);
    Assert.Contains(new JobStatusChanged(jobId, JobStatus.Retrying, 2, null, 1), StatusChanges(harness, jobId));
  }

  [Fact]
  public async Task Late_result_of_the_closed_attempt_does_not_undo_a_retry()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Failed, attempt: 1);

    await PublishAndWaitAsync(harness, new RetryJob(jobId, 1));
    await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, WorkerId, JobResult.Succeeded, 0, null, harness.Time.GetUtcNow()));
    await PublishAndWaitAsync(harness, new AttemptLost(jobId, 1, WorkerId));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    Assert.Equal(JobResult.Failed, Assert.Single(Instance(harness, jobId).Attempts).Result);
  }

  [Fact]
  public async Task RetryJob_for_another_attempt_or_a_second_time_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Failed, attempt: 2);

    await PublishAndWaitAsync(harness, new RetryJob(jobId, 1));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Failed));
    Assert.Equal(0, Instance(harness, jobId).Reopens);

    await PublishAndWaitAsync(harness, new RetryJob(jobId, 2));
    await PublishAndWaitAsync(harness, new RetryJob(jobId, 2));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    Assert.Equal(1, Instance(harness, jobId).Reopens);
  }

  [Theory]
  [InlineData(JobStatus.Succeeded)]
  [InlineData(JobStatus.Canceled)]
  [InlineData(JobStatus.UpstreamFailed)]
  [InlineData(JobStatus.Running)]
  public async Task RetryJob_is_ignored_outside_the_retryable_statuses(string status)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.GetState(status), attempt: 1);

    await PublishAndWaitAsync(harness, new RetryJob(jobId, 1));

    Assert.Equal(status, Instance(harness, jobId).CurrentState);
    Assert.Equal(0, Instance(harness, jobId).Reopens);
  }

  [Fact]
  public async Task ResetJob_blocks_a_finished_task_again_with_its_full_retry_policy()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var runId = Guid.CreateVersion7();
    var jobId = Seed(harness, m => m.Succeeded, attempt: 1, job =>
    {
      job.MaxAttempts = 3;
      job.AttemptLimit = 3;
      job.RunId = runId;
    });

    await PublishAndWaitAsync(harness, new ResetJob(jobId, Start: false));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Blocked));
    var job = Instance(harness, jobId);
    Assert.Equal((4, 1), (job.AttemptLimit, job.Reopens));
    Assert.Null(job.FinishedAt);
    Assert.Null(job.DueAt);
    Assert.Equal(new JobStatusChanged(jobId, JobStatus.Blocked, 1, runId, 1), StatusChanges(harness, jobId).Last());
  }

  [Fact]
  public async Task ResetJob_with_start_schedules_a_canceled_task_and_forgets_the_cancel()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Canceled, attempt: 1, job =>
    {
      job.RunId = Guid.CreateVersion7();
      job.CancelRequestedAt = harness.Time.GetUtcNow();
    });
    harness.Time.Advance(TimeSpan.FromMinutes(1));

    await PublishAndWaitAsync(harness, new ResetJob(jobId, Start: true));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Scheduled));
    var job = Instance(harness, jobId);
    Assert.Equal(harness.Time.GetUtcNow(), job.DueAt);
    Assert.Null(job.CancelRequestedAt);
  }

  [Fact]
  public async Task ResetJob_is_ignored_while_the_task_is_not_finished()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Running, attempt: 1);

    await PublishAndWaitAsync(harness, new ResetJob(jobId, Start: false));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Running));
    Assert.Equal(0, Instance(harness, jobId).Reopens);
  }
}
