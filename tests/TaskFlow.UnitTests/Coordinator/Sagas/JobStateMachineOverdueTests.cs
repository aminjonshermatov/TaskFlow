using MassTransit;
using MassTransit.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Monitoring;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineOverdueTests
{
  private const int TimeoutSeconds = 60;
  private static readonly TimeSpan Grace = new StateGaugesOptions().StuckRunningGrace;
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static Guid SeedRunning(
    JobStateMachineHarness harness, TimeSpan startedAgo, int attempt = 1, Action<JobState>? configure = null,
    Func<JobStateMachine, State>? state = null)
  {
    var jobId = Guid.CreateVersion7();
    var now = harness.Time.GetUtcNow();
    harness.Seed(jobId, job =>
    {
      job.CurrentState = (state?.Invoke(harness.Machine) ?? harness.Machine.Running).Name;
      job.Command = "sleep 600";
      job.TimeoutSeconds = TimeoutSeconds;
      job.CurrentAttempt = attempt;
      job.CreatedAt = now - startedAgo;
      job.UpdatedAt = now;
      job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = attempt, WorkerId = "worker-1", StartedAt = now - startedAgo });
      configure?.Invoke(job);
    });
    return jobId;
  }

  private static async Task<IReceivedMessage<AttemptOverdue>> OverdueAsync(JobStateMachineHarness harness, Guid jobId, int attempt = 1)
  {
    var messageId = NewId.NextGuid();
    await harness.Harness.Bus.Publish(new AttemptOverdue(jobId, attempt), ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await harness.Harness.Consumed.Any<AttemptOverdue>(x => x.Context.MessageId == messageId, Ct));
    return harness.Harness.Consumed.Select<AttemptOverdue>(x => x.Context.MessageId == messageId, Ct).First();
  }

  private static JobState Instance(JobStateMachineHarness harness, Guid jobId) =>
    harness.Saga.Sagas.Contains(jobId) ?? throw new InvalidOperationException($"No saga {jobId}");

  private static List<StopAttempt> Stops(JobStateMachineHarness harness, Guid jobId) =>
    [.. harness.Harness.Published.Select<StopAttempt>(x => x.Context.Message.JobId == jobId, Ct).Select(x => x.Context.Message)];

  private static TimeSpan PastDeadline => TimeSpan.FromSeconds(TimeoutSeconds) + Grace + TimeSpan.FromSeconds(1);

  [Fact]
  public async Task Overdue_attempt_is_lost_and_stopped_on_workers()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = SeedRunning(harness, PastDeadline);

    var consumed = await OverdueAsync(harness, jobId);

    Assert.Null(consumed.Exception);
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Lost));
    var attempt = Assert.Single(Instance(harness, jobId).Attempts);
    Assert.Equal(JobResult.Lost, attempt.Result);
    Assert.StartsWith("attempt overdue", attempt.Error);
    Assert.Equal([new StopAttempt(jobId, 1)], Stops(harness, jobId));
  }

  [Fact]
  public async Task Overdue_attempt_is_retried_when_lost_attempts_are_retried()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = SeedRunning(harness, PastDeadline, configure: job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Lost;
      job.BackoffSeconds = 5;
    });

    await OverdueAsync(harness, jobId);

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    Assert.Equal(harness.Time.GetUtcNow() + TimeSpan.FromSeconds(5), Instance(harness, jobId).DueAt);
    Assert.Single(Stops(harness, jobId));
  }

  [Fact]
  public async Task Overdue_attempt_of_a_job_being_canceled_ends_canceled()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = SeedRunning(harness, PastDeadline, configure: job =>
    {
      job.MaxAttempts = 2;
      job.AttemptLimit = job.MaxAttempts;
      job.RetryOn = RetryOn.Lost;
      job.CancelRequestedAt = harness.Time.GetUtcNow();
    });

    await OverdueAsync(harness, jobId);

    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Canceled));
  }

  [Fact]
  public async Task Attempt_that_is_not_overdue_by_the_saga_clock_is_left_alone()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = SeedRunning(harness, TimeSpan.FromSeconds(TimeoutSeconds) + Grace - TimeSpan.FromSeconds(1));

    var consumed = await OverdueAsync(harness, jobId);

    Assert.Null(consumed.Exception);
    Assert.Equal(harness.Machine.Running.Name, Instance(harness, jobId).CurrentState);
    Assert.Null(Assert.Single(Instance(harness, jobId).Attempts).Result);
    Assert.Empty(Stops(harness, jobId));
  }

  [Fact]
  public async Task Attempt_that_was_paused_gets_the_whole_pause_limit_on_top()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var limit = TimeSpan.FromSeconds(JobLimits.PauseSecondsMax);
    var paused = SeedRunning(harness, limit + PastDeadline - TimeSpan.FromSeconds(2), configure: job => job.Attempts[0].PauseRevision = 2);
    var overdue = SeedRunning(harness, limit + PastDeadline, configure: job => job.Attempts[0].PauseRevision = 2);

    await OverdueAsync(harness, paused);
    await OverdueAsync(harness, overdue);

    Assert.Equal(harness.Machine.Running.Name, Instance(harness, paused).CurrentState);
    Assert.Equal(harness.Machine.Lost.Name, Instance(harness, overdue).CurrentState);
  }

  [Fact]
  public async Task Overdue_for_a_stale_attempt_is_ignored()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = SeedRunning(harness, PastDeadline, attempt: 2);

    var consumed = await OverdueAsync(harness, jobId, attempt: 1);

    Assert.Null(consumed.Exception);
    Assert.Equal(harness.Machine.Running.Name, Instance(harness, jobId).CurrentState);
    Assert.Empty(Stops(harness, jobId));
  }

  [Theory]
  [InlineData("queued")]
  [InlineData("retrying")]
  [InlineData("succeeded")]
  [InlineData("lost")]
  public async Task Overdue_outside_running_is_ignored_without_a_fault(string state)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = SeedRunning(harness, PastDeadline, state: m => m.GetState(state));

    var consumed = await OverdueAsync(harness, jobId);

    Assert.Null(consumed.Exception);
    Assert.Equal(state, Instance(harness, jobId).CurrentState);
    Assert.Empty(Stops(harness, jobId));
  }
}
