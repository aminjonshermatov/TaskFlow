using MassTransit;
using MassTransit.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class RunStateMachineParentOutputsTests
{
  private static readonly Guid Dist = Guid.CreateVersion7();
  private static readonly Guid Report = Guid.CreateVersion7();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static async Task PublishAndWaitAsync<T>(RunStateMachineHarness h, T message)
    where T : class
  {
    var messageId = NewId.NextGuid();
    await h.Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await h.Harness.Consumed.Any<T>(x => x.Context.MessageId == messageId, Ct));
  }

  private static RunState Run(RunStateMachineHarness h, SeededRun run) =>
    h.Runs.Sagas.Contains(run.RunId) ?? throw new InvalidOperationException("No run saga");

  private static JobState Job(RunStateMachineHarness h, SeededRun run, string key) =>
    h.Jobs.Sagas.Contains(run[key]) ?? throw new InvalidOperationException($"No job saga for {key}");

  private static SeededRun BuildTestReport(RunStateMachineHarness h, List<string>? parentOutputs) =>
    h.SeedRun(
      [],
      (state, ids) =>
      {
        state.TaskOutputs =
        [
          new RunTaskOutput { RunId = state.CorrelationId, JobId = ids["build"], OutputName = "dist" },
          new RunTaskOutput { RunId = state.CorrelationId, JobId = ids["test"], OutputName = "report" },
          new RunTaskOutput { RunId = state.CorrelationId, JobId = ids["test"], OutputName = "coverage" },
        ];
        state.Tasks.Single(task => task.TaskKey == "report").ParentOutputs = parentOutputs;
      },
      ("build", [], TriggerRule.AllSuccess),
      ("test", [], TriggerRule.AllSuccess),
      ("report", ["build", "test"], TriggerRule.AllDone));

  private static async Task FinishParentsAsync(RunStateMachineHarness h, SeededRun run)
  {
    await PublishAndWaitAsync(h, new JobCompleted(run.RunId, run["build"], JobStatus.Succeeded, [new CompletedOutput("dist", Dist)]));
    await PublishAndWaitAsync(h, new JobCompleted(run.RunId, run["test"], JobStatus.Failed, [new CompletedOutput("report", Report)]));
    Assert.Equal(run["report"], await h.Jobs.Exists(run["report"], m => m.Scheduled));
  }

  private static UnblockJob Unblocked(RunStateMachineHarness h, SeededRun run) =>
    h.Harness.Published.Select<UnblockJob>(x => x.Context.Message.JobId == run["report"], Ct).Single().Context.Message;

  [Fact]
  public async Task By_default_the_child_gets_every_output_of_every_parent_and_sees_the_missing_one()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = BuildTestReport(h, parentOutputs: null);

    await FinishParentsAsync(h, run);

    Assert.Equal(
      [
        new ParentInput("build", "dist", JobStatus.Succeeded, Dist),
        new ParentInput("test", "coverage", JobStatus.Failed, null),
        new ParentInput("test", "report", JobStatus.Failed, Report),
      ],
      Unblocked(h, run).Inputs);
    Assert.Equal(
      [
        ("inputs/build/dist", Dist, "build", "dist", JobStatus.Succeeded),
        ("inputs/test/coverage", (Guid?)null, "test", "coverage", JobStatus.Failed),
        ("inputs/test/report", Report, "test", "report", JobStatus.Failed),
      ],
      Job(h, run, "report").Inputs
        .OrderBy(input => input.Path, StringComparer.Ordinal)
        .Select(input => (input.Path, input.ResourceId, input.ParentKey!, input.OutputName!, input.ParentStatus!)));
    Assert.Equal(
      [("coverage", null), ("dist", Dist), ("report", Report)],
      Run(h, run).TaskOutputs.OrderBy(output => output.OutputName, StringComparer.Ordinal).Select(output => (output.OutputName, output.ResourceId)));
  }

  [Fact]
  public async Task None_gives_the_child_nothing()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = BuildTestReport(h, parentOutputs: []);

    await FinishParentsAsync(h, run);

    Assert.Null(Unblocked(h, run).Inputs);
    Assert.Empty(Job(h, run, "report").Inputs);
  }

  [Fact]
  public async Task A_list_picks_a_whole_parent_or_one_output()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = BuildTestReport(h, parentOutputs: ["build", "test.report"]);

    await FinishParentsAsync(h, run);

    Assert.Equal(
      ["build.dist", "test.report"],
      Unblocked(h, run).Inputs!.Select(input => $"{input.ParentKey}.{input.Output}"));
  }

  [Fact]
  public async Task Parent_without_outputs_is_listed_with_its_status()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = BuildTestReport(h, parentOutputs: ["test"]);

    await PublishAndWaitAsync(h, new JobCompleted(run.RunId, run["build"], JobStatus.Succeeded, [new CompletedOutput("dist", Dist)]));
    await PublishAndWaitAsync(h, new JobCompleted(run.RunId, run["test"], JobStatus.Canceled));
    Assert.Equal(run["report"], await h.Jobs.Exists(run["report"], m => m.Scheduled));

    Assert.Equal(
      [
        new ParentInput("test", "coverage", JobStatus.Canceled, null),
        new ParentInput("test", "report", JobStatus.Canceled, null),
      ],
      Unblocked(h, run).Inputs);
  }

  [Fact]
  public async Task Retried_parent_gives_the_reset_child_its_new_outputs()
  {
    await using var h = await RunStateMachineHarness.StartAsync();
    var run = BuildTestReport(h, parentOutputs: ["test.report"]);
    await PublishAndWaitAsync(h, new UnblockJob(run["test"]));
    Assert.True(await h.Jobs.Consumed.Any<UnblockJob>(x => x.Context.Message.JobId == run["test"], Ct));
    var test = Job(h, run, "test");
    test.CurrentState = JobStatus.Failed;
    test.CurrentAttempt = 1;
    test.Attempts.Add(new JobAttempt { JobId = test.CorrelationId, Attempt = 1, Result = JobResult.Failed });
    await FinishParentsAsync(h, run);
    var report = Job(h, run, "report");
    report.CurrentState = JobStatus.Succeeded;
    await PublishAndWaitAsync(h, new JobCompleted(run.RunId, run["report"], JobStatus.Succeeded));

    await PublishAndWaitAsync(h, new RetryRunTask(run.RunId, run["test"], 1, RetryDownstream.All));
    Assert.Equal(run["report"], await h.Jobs.Exists(run["report"], m => m.Blocked));
    Assert.All(Run(h, run).TaskOutputs.Where(output => output.JobId == run["test"]), output => Assert.Null(output.ResourceId));
    Assert.Empty(Job(h, run, "report").Inputs);

    var newReport = Guid.CreateVersion7();
    await PublishAndWaitAsync(h, new JobCompleted(run.RunId, run["test"], JobStatus.Succeeded, [new CompletedOutput("report", newReport)]));
    Assert.Equal(run["report"], await h.Jobs.Exists(run["report"], m => m.Scheduled));

    var input = Assert.Single(Job(h, run, "report").Inputs);
    Assert.Equal(("inputs/test/report", newReport, JobStatus.Succeeded), (input.Path, input.ResourceId, input.ParentStatus));
  }
}
