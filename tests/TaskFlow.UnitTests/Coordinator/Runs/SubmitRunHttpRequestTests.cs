using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Runs.Http;

namespace TaskFlow.UnitTests.Coordinator.Runs;

public sealed class SubmitRunHttpRequestTests
{
  private static SubmitRunTaskHttpRequest Task(string key, params string[] dependsOn) =>
    new(key, $"echo {key}", 10, DependsOn: dependsOn.Length == 0 ? null : dependsOn);

  private static SubmitRunHttpRequest Run(params SubmitRunTaskHttpRequest[] tasks) => new("nightly", tasks);

  [Fact]
  public void Valid_graph_becomes_a_command_with_defaults()
  {
    Assert.True(SubmitRunHttpRequest.TryToCommand(Run(Task("a"), Task("b", "a")), out var command, out _));

    var b = command.Tasks.Single(t => t.Key == "b");
    Assert.Equal(["a"], b.DependsOn);
    Assert.Equal(TriggerRule.AllSuccess, b.TriggerRule);
    Assert.Equal("b", b.Job.Name);
  }

  [Fact]
  public void Cycle_lists_only_the_tasks_on_it_not_those_that_depend_on_it()
  {
    var ok = SubmitRunHttpRequest.TryToCommand(
      Run(Task("root"), Task("a", "root", "c"), Task("b", "a"), Task("c", "b"), Task("leaf", "c")), out _, out var errors);

    Assert.False(ok);
    Assert.Equal("Tasks depend on each other in a cycle: a, b, c.", Assert.Single(errors!["Tasks"]));
  }

  [Fact]
  public void More_than_the_task_limit_is_rejected()
  {
    var tasks = Enumerable.Range(0, RunLimits.MaxTasks + 1).Select(i => Task($"t{i}")).ToArray();

    Assert.False(SubmitRunHttpRequest.TryToCommand(Run(tasks), out _, out var errors));
    Assert.Contains("Tasks", errors!.Keys);
  }

  [Fact]
  public void More_than_the_dependency_limit_is_rejected()
  {
    var roots = Enumerable.Range(0, 50).Select(i => $"r{i}").ToArray();
    var tasks = roots.Select(key => Task(key))
      .Concat(Enumerable.Range(0, 41).Select(i => Task($"c{i}", roots)))
      .ToArray();

    Assert.False(SubmitRunHttpRequest.TryToCommand(Run(tasks), out _, out var errors));
    Assert.Contains("2050", Assert.Single(errors!["Tasks"]), StringComparison.Ordinal);
  }

  [Fact]
  public void Fingerprint_ignores_the_order_of_dependencies_but_not_the_trigger_rule()
  {
    var first = Run(Task("a"), Task("b"), Task("c", "a", "b"));
    var reordered = Run(Task("a"), Task("b"), Task("c", "b", "a"));
    var otherRule = Run(Task("a"), Task("b"), Task("c", "a", "b") with { TriggerRule = "all_done" });

    Assert.Equal(RunFingerprint.Compute(first), RunFingerprint.Compute(reordered));
    Assert.NotEqual(RunFingerprint.Compute(first), RunFingerprint.Compute(otherRule));
  }

  [Fact]
  public void Null_in_place_of_a_task_is_a_validation_error_not_a_crash()
  {
    var request = new SubmitRunHttpRequest("nightly", [Task("a"), null!]);

    Assert.False(SubmitRunHttpRequest.TryToCommand(request, out _, out var errors));
    Assert.Contains("Tasks[1]", errors!.Keys);
  }
}
