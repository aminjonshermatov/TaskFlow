using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineMetricsTests
{
  private const string WorkerId = "worker-1";

  private static readonly TimeSpan Lag = TimeSpan.FromSeconds(3);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Theory]
  [InlineData(JobResult.Succeeded, JobStatus.Succeeded)]
  [InlineData(JobResult.Failed, JobStatus.Failed)]
  [InlineData(JobResult.TimedOut, JobStatus.TimedOut)]
  [InlineData(JobResult.OutOfMemory, JobStatus.OutOfMemory)]
  [InlineData(JobResult.Canceled, JobStatus.Canceled)]
  public async Task Terminal_transition_counts_one_finished_job_by_status(JobResult result, string status)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var finished = Finished(harness);
    var jobId = Seed(harness, m => m.Running, attempt: 1);

    await PublishAndWaitAsync(harness, Result(harness, jobId, attempt: 1, result));

    var measurement = Assert.Single(finished.GetMeasurementSnapshot());
    Assert.Equal(1, measurement.Value);
    Assert.Equal(status, measurement.Tags[JobMetrics.ResultTag]);
  }

  [Fact]
  public async Task Failure_that_is_retried_is_not_counted_as_finished()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var finished = Finished(harness);
    var jobId = Seed(harness, m => m.Running, attempt: 1, job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Failed;
    });

    await PublishAndWaitAsync(harness, Result(harness, jobId, attempt: 1, JobResult.Failed));

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    Assert.Empty(finished.GetMeasurementSnapshot());
  }

  [Fact]
  public async Task Cancel_of_a_scheduled_job_counts_it_as_canceled()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var finished = Finished(harness);
    var jobId = Seed(harness, m => m.Scheduled);

    await PublishAndWaitAsync(harness, new CancelJobRequested(jobId));

    var measurement = Assert.Single(finished.GetMeasurementSnapshot());
    Assert.Equal(JobStatus.Canceled, measurement.Tags[JobMetrics.ResultTag]);
  }

  [Fact]
  public async Task First_attempt_start_records_the_schedule_lag_once()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var lag = ScheduleLag(harness);
    var startAt = harness.Time.GetUtcNow();
    var jobId = Seed(harness, m => m.Queued, attempt: 1, job => job.StartAt = startAt);

    await PublishAndWaitAsync(harness, new JobStarted(jobId, 1, WorkerId, startAt + Lag));
    await PublishAndWaitAsync(harness, new JobStarted(jobId, 1, WorkerId, startAt + Lag + Lag));

    Assert.Equal(Lag.TotalSeconds, Assert.Single(lag.GetMeasurementSnapshot()).Value);
  }

  [Fact]
  public async Task Late_start_after_the_finish_still_records_the_schedule_lag_once()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var lag = ScheduleLag(harness);
    var startAt = harness.Time.GetUtcNow();
    var jobId = Seed(harness, m => m.Queued, attempt: 1, job => job.StartAt = startAt);

    await PublishAndWaitAsync(harness, Result(harness, jobId, attempt: 1, JobResult.Succeeded));
    Assert.Empty(lag.GetMeasurementSnapshot());
    await PublishAndWaitAsync(harness, new JobStarted(jobId, 1, WorkerId, startAt + Lag));

    Assert.Equal(Lag.TotalSeconds, Assert.Single(lag.GetMeasurementSnapshot()).Value);
  }

  [Fact]
  public async Task Start_of_a_retry_does_not_record_the_schedule_lag()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var lag = ScheduleLag(harness);
    var startAt = harness.Time.GetUtcNow();
    var jobId = Seed(harness, m => m.Queued, attempt: 2, job => job.StartAt = startAt);

    await PublishAndWaitAsync(harness, new JobStarted(jobId, 2, WorkerId, startAt + Lag));

    Assert.Empty(lag.GetMeasurementSnapshot());
  }

  [Fact]
  public async Task Worker_clock_behind_the_coordinator_records_zero_lag()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    using var lag = ScheduleLag(harness);
    var startAt = harness.Time.GetUtcNow();
    var jobId = Seed(harness, m => m.Queued, attempt: 1, job => job.StartAt = startAt);

    await PublishAndWaitAsync(harness, new JobStarted(jobId, 1, WorkerId, startAt - Lag));

    Assert.Equal(0, Assert.Single(lag.GetMeasurementSnapshot()).Value);
  }

  private static MetricCollector<long> Finished(JobStateMachineHarness harness) =>
    new(harness.Meters, OtelConstants.TaskFlow, JobMetrics.FinishedName);

  private static MetricCollector<double> ScheduleLag(JobStateMachineHarness harness) =>
    new(harness.Meters, OtelConstants.TaskFlow, JobMetrics.ScheduleLagName);

  private static Guid Seed(
    JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt = 0, Action<JobState>? configure = null)
  {
    var jobId = Guid.CreateVersion7();
    var stateName = state(harness.Machine).Name;
    var now = harness.Time.GetUtcNow();

    harness.Seed(jobId, job =>
    {
      job.CurrentState = stateName;
      job.Command = "echo hi";
      job.TimeoutSeconds = 10;
      job.CurrentAttempt = attempt;
      job.StartAt = now;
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

  private static JobFinished Result(JobStateMachineHarness harness, Guid jobId, int attempt, JobResult result) =>
    new(jobId, attempt, WorkerId, result, ExitCode: 0, Error: null, FinishedAt: harness.Time.GetUtcNow());

  private static async Task PublishAndWaitAsync<T>(JobStateMachineHarness harness, T message)
    where T : class
  {
    var messageId = NewId.NextGuid();
    await harness.Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);

    Assert.True(await harness.Harness.Consumed.Any<T>(x => x.Context.MessageId == messageId, Ct));
    Assert.Null(harness.Harness.Consumed.Select<T>(x => x.Context.MessageId == messageId, Ct).First().Exception);
  }
}
