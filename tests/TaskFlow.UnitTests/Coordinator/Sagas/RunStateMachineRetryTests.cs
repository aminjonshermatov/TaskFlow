using MassTransit;
using MassTransit.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class RunStateMachineRetryTests
{
  private const TriggerRule AllSuccess = TriggerRule.AllSuccess;
  private const TriggerRule AllDone = TriggerRule.AllDone;
  private const TriggerRule AnySuccess = TriggerRule.AnySuccess;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static (string, string[], TriggerRule) Task(string key, TriggerRule rule = AllSuccess, params string[] dependsOn) =>
    (key, dependsOn, rule);

  private static async Task PublishAndWaitAsync<T>(RunStateMachineHarness h, T message)
    where T : class
  {
    var messageId = NewId.NextGuid();
    await h.Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await h.Harness.Consumed.Any<T>(x => x.Context.MessageId == messageId, Ct));
  }

  private static Task CompleteAsync(RunStateMachineHarness h, SeededRun run, string key, string status) =>
    PublishAndWaitAsync(h, new JobCompleted(run.RunId, run[key], status));

  private static async Task FailAsync(RunStateMachineHarness h, SeededRun run, string key)
  {
    Assert.Equal(run[key], await h.Jobs.Exists(run[key], m => m.Scheduled));
    var job = Job(h, run, key);
    job.CurrentState = JobStatus.Failed;
    job.CurrentAttempt = 1;
    job.Attempts.Add(new JobAttempt { JobId = job.CorrelationId, Attempt = 1, Result = JobResult.Failed });
    await CompleteAsync(h, run, key, JobStatus.Failed);
    await WaitForCopyAsync(h, run, key, JobStatus.Failed);
  }

  private static async Task WaitForCopyAsync(RunStateMachineHarness h, SeededRun run, string key, string status)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(30));
    while (Copy(h, run, key).Status != status)
    {
      await System.Threading.Tasks.Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
    }
  }

  private static Task RetryAsync(RunStateMachineHarness h, SeededRun run, string key, RetryDownstream downstream) =>
    PublishAndWaitAsync(h, new RetryRunTask(run.RunId, run[key], 1, downstream));

  private static JobState Job(RunStateMachineHarness h, SeededRun run, string key) =>
    h.Jobs.Sagas.Contains(run[key]) ?? throw new InvalidOperationException($"No job saga for {key}");

  private static RunState Run(RunStateMachineHarness h, SeededRun run) =>
    h.Runs.Sagas.Contains(run.RunId) ?? throw new InvalidOperationException("No run saga");

  private static RunTask Copy(RunStateMachineHarness h, SeededRun run, string key) =>
    Run(h, run).Tasks.Single(task => task.TaskKey == key);

  private static List<ResetJob> Resets(RunStateMachineHarness h, SeededRun run, string key) =>
    [.. h.Harness.Published.Select<ResetJob>(x => x.Context.Message.JobId == run[key], Ct).Select(x => x.Context.Message)];

  private static SeededRun SpecExample(RunStateMachineHarness h, params string[] running) =>
    h.SeedRun(
      running,
      Task("fetch"),
      Task("test", AllSuccess, "fetch"),
      Task("lint", AllSuccess, "fetch"),
      Task("deploy", AllSuccess, "test", "lint"),
      Task("report", AllDone, "test", "lint"));

  [Fact]
  public async Task Retry_of_a_failed_task_blocks_its_skipped_children_again_and_reopens_the_run()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = SpecExample(h);
    await CompleteAsync(h, run, "fetch", JobStatus.Succeeded);
    await CompleteAsync(h, run, "lint", JobStatus.Succeeded);
    await FailAsync(h, run, "test");
    Assert.Equal(run["deploy"], await h.Jobs.Exists(run["deploy"], m => m.UpstreamFailed));
    await CompleteAsync(h, run, "report", JobStatus.Succeeded);
    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Failed));

    await RetryAsync(h, run, "test", RetryDownstream.Skipped);

    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Running));
    Assert.Null(Run(h, run).FinishedAt);
    Assert.Equal(run["test"], await h.Jobs.Exists(run["test"], m => m.Retrying));
    Assert.Equal(run["deploy"], await h.Jobs.Exists(run["deploy"], m => m.Blocked));
    Assert.Equal(1, Job(h, run, "deploy").Reopens);
    Assert.Equal((null, false), (Copy(h, run, "deploy").Status, Copy(h, run, "deploy").Released));
    Assert.Equal((null, true), (Copy(h, run, "test").Status, Copy(h, run, "test").Released));
    Assert.Equal(JobStatus.Succeeded, Copy(h, run, "report").Status);

    await CompleteAsync(h, run, "test", JobStatus.Succeeded);
    Assert.Equal(run["deploy"], await h.Jobs.Exists(run["deploy"], m => m.Scheduled));
    await CompleteAsync(h, run, "deploy", JobStatus.Succeeded);

    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Succeeded));
    Assert.NotNull(Run(h, run).FinishedAt);
    Assert.Empty(Resets(h, run, "report"));
  }

  [Fact]
  public async Task Retry_with_all_downstream_also_reruns_tasks_that_already_finished()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = SpecExample(h);
    await CompleteAsync(h, run, "fetch", JobStatus.Succeeded);
    await CompleteAsync(h, run, "lint", JobStatus.Succeeded);
    await FailAsync(h, run, "test");
    await CompleteAsync(h, run, "report", JobStatus.Succeeded);
    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Failed));
    Assert.Equal(JobStatus.Succeeded, Copy(h, run, "report").Status);

    await RetryAsync(h, run, "test", RetryDownstream.All);

    Assert.Equal([new ResetJob(run["report"], Start: false)], Resets(h, run, "report"));
    Assert.Equal([new ResetJob(run["deploy"], Start: false)], Resets(h, run, "deploy"));
    Assert.Equal((null, false), (Copy(h, run, "report").Status, Copy(h, run, "report").Released));
    Assert.Empty(Resets(h, run, "lint"));
    Assert.Equal(JobStatus.Succeeded, Copy(h, run, "lint").Status);
  }

  [Fact]
  public async Task Reset_task_whose_any_success_rule_is_already_met_starts_at_once()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = h.SeedRun(
      Task("source"),
      Task("mirror1", AllSuccess, "source"),
      Task("mirror2", AllSuccess, "source"),
      Task("use", AnySuccess, "mirror1", "mirror2"));
    await CompleteAsync(h, run, "source", JobStatus.Succeeded);
    Assert.Equal(run["mirror1"], await h.Jobs.Exists(run["mirror1"], m => m.Scheduled));
    await CompleteAsync(h, run, "mirror2", JobStatus.Succeeded);
    await CompleteAsync(h, run, "use", JobStatus.Succeeded);
    await FailAsync(h, run, "mirror1");
    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Failed));

    await RetryAsync(h, run, "mirror1", RetryDownstream.All);

    Assert.Equal([new ResetJob(run["use"], Start: true)], Resets(h, run, "use"));
    Assert.Equal((null, true), (Copy(h, run, "use").Status, Copy(h, run, "use").Released));
  }

  [Fact]
  public async Task Retry_while_other_tasks_still_run_keeps_the_run_running()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = SpecExample(h, "lint");
    await CompleteAsync(h, run, "fetch", JobStatus.Succeeded);
    await FailAsync(h, run, "test");

    await RetryAsync(h, run, "test", RetryDownstream.Skipped);

    Assert.Equal(run.RunId, await h.Runs.Exists(run.RunId, m => m.Running));
    Assert.Equal(run["test"], await h.Jobs.Exists(run["test"], m => m.Retrying));
    Assert.Single(h.Harness.Published.Select<RetryJob>(x => x.Context.Message.JobId == run["test"], Ct));
  }

  [Fact]
  public async Task Retry_is_ignored_for_a_task_that_did_not_fail_or_was_already_retried()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = SpecExample(h);
    await CompleteAsync(h, run, "fetch", JobStatus.Succeeded);
    await FailAsync(h, run, "test");

    await RetryAsync(h, run, "fetch", RetryDownstream.All);
    await RetryAsync(h, run, "test", RetryDownstream.Skipped);
    await RetryAsync(h, run, "test", RetryDownstream.Skipped);

    Assert.Empty(h.Harness.Published.Select<RetryJob>(x => x.Context.Message.JobId == run["fetch"], Ct));
    Assert.Single(h.Harness.Published.Select<RetryJob>(x => x.Context.Message.JobId == run["test"], Ct));
  }

  [Fact]
  public async Task Retry_is_ignored_once_the_run_is_being_canceled()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = SpecExample(h, "lint");
    await CompleteAsync(h, run, "fetch", JobStatus.Succeeded);
    await FailAsync(h, run, "test");
    await PublishAndWaitAsync(h, new CancelRunRequested(run.RunId));

    await RetryAsync(h, run, "test", RetryDownstream.Skipped);

    Assert.Empty(h.Harness.Published.Select<RetryJob>(x => x.Context.Message.JobId == run["test"], Ct));
    Assert.Equal(JobStatus.Failed, Copy(h, run, "test").Status);
  }
}
