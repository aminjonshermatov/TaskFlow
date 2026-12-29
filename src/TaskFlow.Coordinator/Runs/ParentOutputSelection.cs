using TaskFlow.Contracts.Resources;

namespace TaskFlow.Coordinator.Runs;

public static class ParentOutputSelection
{
  public const string All = "all";
  public const string None = "none";
  public const char Separator = '.';

  public static bool Selects(IReadOnlyCollection<string>? selection, string parentKey, string output) =>
    selection is null
    || selection.Contains(parentKey)
    || selection.Contains($"{parentKey}{Separator}{output}");

  public static IReadOnlyList<string> ReservedPaths(SubmitRunTaskCommand task, IReadOnlyDictionary<string, SubmitRunTaskCommand> byKey) =>
    [.. task.DependsOn
      .SelectMany(parent => (byKey[parent].Job.Outputs ?? []).Select(output => (Parent: parent, Output: output.Name)))
      .Where(pair => Selects(task.ParentOutputs, pair.Parent, pair.Output))
      .Select(pair => ParentInput.PathOf(pair.Parent, pair.Output))];
}
