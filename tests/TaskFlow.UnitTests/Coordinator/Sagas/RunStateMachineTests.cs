using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class RunStateMachineTests
{
  private const TriggerRule AllSuccess = TriggerRule.AllSuccess;
  private const TriggerRule AllDone = TriggerRule.AllDone;
  private const TriggerRule AnySuccess = TriggerRule.AnySuccess;
  private const TriggerRule AnyDone = TriggerRule.AnyDone;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static (string, string[], TriggerRule) Task(string key, TriggerRule rule = AllSuccess, params string[] dependsOn) =>
    (key, dependsOn, rule);

  private static async Task CompleteAsync(RunStateMachineHarness h, SeededRun run, string key, string status)
  {
    var messageId = NewId.NextGuid();
    await h.Harness.Bus.Publish(new JobCompleted(run.RunId, run[key], status), ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await h.Harness.Consumed.Any<JobCompleted>(x => x.Context.MessageId == messageId, Ct));
  }


  private static async Task CancelRunAsync(RunStateMachineHarness h, SeededRun run)
  {
    var messageId = NewId.NextGuid();
    await h.Harness.Bus.Publish(new CancelRunRequested(run.RunId), ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await h.Harness.Consumed.Any<CancelRunRequested>(x => x.Context.MessageId == messageId, Ct));
  }

  private static JobState Job(RunStateMachineHarness h, SeededRun run, string key) =>
    h.Jobs.Sagas.Contains(run[key]) ?? throw new InvalidOperationException($"No job saga for {key}");

  private static RunState Run(RunStateMachineHarness h, SeededRun run) =>
    h.Runs.Sagas.Contains(run.RunId) ?? throw new InvalidOperationException("No run saga");

  private static int Published<T>(RunStateMachineHarness h, Func<T, bool> filter)
    where T : class =>
    h.Harness.Published.Select<T>(x => filter(x.Context.Message), Ct).Count();

  private static async Task AssertStillBlockedAsync(RunStateMachineHarness h, SeededRun run, string key)
  {
    Assert.False(Run(h, run).Tasks.Single(t => t.TaskKey == key).Released);
    Assert.Equal(run[key], await h.Jobs.Exists(run[key], m => m.Blocked));
  }

  [Fact]
  public async Task Succeeded_parent_unblocks_its_child()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("fetch"), Task("build", AllSuccess, "fetch"));

    await CompleteAsync(h, run, "fetch", "succeeded");

    Assert.Equal(run["build"], await h.Jobs.Exists(run["build"], m => m.Scheduled));
    Assert.Equal(h.Time.GetUtcNow(), Job(h, run, "build").DueAt);
    var task = Run(h, run).Tasks.Single(t => t.TaskKey == "build");
    Assert.True(task.Released);
    Assert.Null(task.Status);
    Assert.Equal("running", Run(h, run).CurrentState);
  }

  [Fact]
  public async Task Spec_example_failed_test_runs_report_and_skips_the_rest_and_the_run_fails()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(
      Task("fetch"),
      Task("build", AllSuccess, "fetch"),
      Task("test", AllSuccess, "build"),
      Task("lint", AllSuccess, "fetch"),
      Task("deploy", AllSuccess, "test", "lint"),
      Task("report", AllDone, "test", "lint"));

    await CompleteAsync(h, run, "fetch", "succeeded");
    await CompleteAsync(h, run, "build", "succeeded");
    await CompleteAsync(h, run, "lint", "succeeded");
    await AssertStillBlockedAsync(h, run, "report");
    await CompleteAsync(h, run, "test", "failed");

    Assert.Equal(run["report"], await h.Jobs.Exists(run["report"], m => m.Scheduled));
    Assert.Equal(run["deploy"], await h.Jobs.Exists(run["deploy"], m => m.UpstreamFailed));
    Assert.Equal("running", Run(h, run).CurrentState);

    await CompleteAsync(h, run, "report", "succeeded");

    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Failed));
    Assert.NotNull(Run(h, run).FinishedAt);
    Assert.Equal("upstream_failed", Run(h, run).Tasks.Single(t => t.TaskKey == "deploy").Status);
  }

  [Fact]
  public async Task Upstream_failed_cascades_down_the_chain_but_not_to_all_done()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(
      Task("a"),
      Task("b", AllSuccess, "a"),
      Task("c", AllSuccess, "b"),
      Task("cleanup", AllDone, "c"));

    await CompleteAsync(h, run, "a", "failed");

    Assert.Equal(run["b"], await h.Jobs.Exists(run["b"], m => m.UpstreamFailed));
    Assert.Equal(run["c"], await h.Jobs.Exists(run["c"], m => m.UpstreamFailed));
    Assert.Equal(run["cleanup"], await h.Jobs.Exists(run["cleanup"], m => m.Scheduled));
    Assert.Equal(1, Published<SkipJob>(h, m => m.JobId == run["b"]));
    Assert.Equal(1, Published<SkipJob>(h, m => m.JobId == run["c"]));
  }

  [Fact]
  public async Task Any_success_starts_on_the_first_succeeded_parent_while_others_still_run()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("mirror1"), Task("mirror2"), Task("use", AnySuccess, "mirror1", "mirror2"));

    await CompleteAsync(h, run, "mirror2", "succeeded");

    Assert.Equal(run["use"], await h.Jobs.Exists(run["use"], m => m.Scheduled));

    await CompleteAsync(h, run, "mirror1", "failed");

    Assert.Equal(1, Published<UnblockJob>(h, m => m.JobId == run["use"]));
    Assert.Equal(0, Published<SkipJob>(h, m => m.JobId == run["use"]));
  }

  [Fact]
  public async Task Any_success_is_skipped_when_every_parent_ended_without_success()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("mirror1"), Task("mirror2"), Task("use", AnySuccess, "mirror1", "mirror2"));

    await CompleteAsync(h, run, "mirror1", "failed");
    await AssertStillBlockedAsync(h, run, "use");
    await CompleteAsync(h, run, "mirror2", "timed_out");

    Assert.Equal(run["use"], await h.Jobs.Exists(run["use"], m => m.UpstreamFailed));
  }

  [Fact]
  public async Task Any_done_starts_on_the_first_parent_whatever_its_result()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("slow"), Task("watchdog"), Task("alert", AnyDone, "slow", "watchdog"));

    await CompleteAsync(h, run, "watchdog", "failed");

    Assert.Equal(run["alert"], await h.Jobs.Exists(run["alert"], m => m.Scheduled));
    await CompleteAsync(h, run, "slow", "succeeded");
    Assert.Equal(1, Published<UnblockJob>(h, m => m.JobId == run["alert"]));
  }

  [Fact]
  public async Task Duplicate_JobCompleted_with_a_new_message_id_releases_the_child_once()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("fetch"), Task("build", AllSuccess, "fetch"));

    await CompleteAsync(h, run, "fetch", "succeeded");
    await CompleteAsync(h, run, "fetch", "succeeded");

    Assert.Equal(1, Published<UnblockJob>(h, m => m.JobId == run["build"]));
  }

  [Fact]
  public async Task Run_succeeds_when_every_task_succeeded_and_announces_it()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("fetch"), Task("build", AllSuccess, "fetch"));

    await CompleteAsync(h, run, "fetch", "succeeded");
    await CompleteAsync(h, run, "build", "succeeded");

    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Succeeded));
    Assert.Equal(h.Time.GetUtcNow(), Run(h, run).FinishedAt);
    Assert.True(await h.Harness.Published.Any<RunStatusChanged>(
      x => x.Context.Message == new RunStatusChanged(run.RunId, "succeeded"), Ct));
  }

  [Fact]
  public async Task Cancel_cancels_blocked_tasks_at_once_and_the_run_ends_canceled_when_running_ones_stop()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(["fetch"], Task("fetch"), Task("build", AllSuccess, "fetch"), Task("test", AllSuccess, "build"));

    await CancelRunAsync(h, run);

    Assert.Equal(run["build"], await h.Jobs.Exists(run["build"], m => m.Canceled));
    Assert.Equal(run["test"], await h.Jobs.Exists(run["test"], m => m.Canceled));
    Assert.True(await h.Harness.Published.Any<CancelJob>(x => x.Context.Message.JobId == run["fetch"], Ct));
    Assert.Equal("running", Run(h, run).CurrentState);
    Assert.NotNull(Run(h, run).CancelRequestedAt);

    await CompleteAsync(h, run, "fetch", "canceled");

    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Canceled));
    Assert.Equal(1, Published<CancelJobRequested>(h, m => m.JobId == run["fetch"]));
    Assert.Equal(0, Published<UnblockJob>(h, _ => true));
  }

  [Fact]
  public async Task Parent_finishing_after_a_run_cancel_does_not_unblock_anything()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(["fetch"], Task("fetch"), Task("build", AllSuccess, "fetch"));
    await CancelRunAsync(h, run);
    Assert.Equal(run["build"], await h.Jobs.Exists(run["build"], m => m.Canceled));

    await CompleteAsync(h, run, "fetch", "succeeded");

    Assert.Equal(0, Published<UnblockJob>(h, _ => true));
    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Canceled));
  }

  [Fact]
  public async Task Events_for_a_finished_run_are_ignored_without_a_fault()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("only"));
    await CompleteAsync(h, run, "only", "succeeded");
    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Succeeded));

    await CompleteAsync(h, run, "only", "failed");
    await CancelRunAsync(h, run);

    Assert.Equal("succeeded", Run(h, run).CurrentState);
    Assert.Empty(h.Harness.Published.Select<Fault<JobCompleted>>(Ct));
    Assert.Empty(h.Harness.Published.Select<Fault<CancelRunRequested>>(Ct));
  }

  [Fact]
  public async Task JobCompleted_for_a_job_outside_the_run_is_logged_and_ignored()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(Task("fetch"), Task("build", AllSuccess, "fetch"));
    var stranger = Guid.CreateVersion7();

    await h.Harness.Bus.Publish(new JobCompleted(run.RunId, stranger, "succeeded"), Ct);
    Assert.True(await h.Harness.Consumed.Any<JobCompleted>(x => x.Context.Message.JobId == stranger, Ct));

    Assert.All(Run(h, run).Tasks, t => Assert.Null(t.Status));
    var warning = Assert.Single(h.Logs.GetSnapshot(), r => r.Level == Microsoft.Extensions.Logging.LogLevel.Warning
      && r.Message.Contains(stranger.ToString(), StringComparison.Ordinal));
    Assert.Contains(run.RunId.ToString(), warning.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task Finished_run_is_counted_by_status_with_its_duration()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    using var finished = new MetricCollector<long>(
      h.Meters, OtelConstants.TaskFlow, RunMetrics.FinishedName);
    using var duration = new MetricCollector<double>(
      h.Meters, OtelConstants.TaskFlow, RunMetrics.DurationName);
    var run = h.SeedRun(Task("only"));
    h.Time.Advance(TimeSpan.FromSeconds(90));

    await CompleteAsync(h, run, "only", "failed");
    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Failed));

    var count = Assert.Single(finished.GetMeasurementSnapshot());
    Assert.Equal(("failed", 1L), ((string)count.Tags[RunMetrics.StatusTag]!, count.Value));
    var seconds = Assert.Single(duration.GetMeasurementSnapshot());
    Assert.Equal((90d, "failed"), (seconds.Value, (string)seconds.Tags[RunMetrics.StatusTag]!));
  }
}
