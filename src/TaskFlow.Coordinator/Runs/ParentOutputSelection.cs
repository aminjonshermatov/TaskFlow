using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Resources;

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

  public static IReadOnlyList<string> ParentTargets(SubmitRunTaskCommand task, IReadOnlyDictionary<string, SubmitRunTaskCommand> byKey) =>
    [.. Selected(task, byKey).Select(pair => ResourceFiles.Under(ParentInput.DirectoryOf(pair.Parent), ResourcePaths.BaseName(pair.Path)))];

  public static IReadOnlyList<string> ParentDirectories(SubmitRunTaskCommand task, IReadOnlyDictionary<string, SubmitRunTaskCommand> byKey) =>
    [.. Selected(task, byKey).Select(pair => ParentInput.DirectoryOf(pair.Parent)).Distinct(StringComparer.Ordinal)];

  private static IEnumerable<(string Parent, string Path)> Selected(SubmitRunTaskCommand task, IReadOnlyDictionary<string, SubmitRunTaskCommand> byKey) =>
    task.DependsOn
      .SelectMany(parent => (byKey[parent].Job.Outputs ?? []).Select(output => (Parent: parent, Output: output)))
      .Where(pair => Selects(task.ParentOutputs, pair.Parent, pair.Output.Name))
      .Select(pair => (pair.Parent, pair.Output.Path));
}
