using System.Collections.Frozen;

namespace TaskFlow.Coordinator.Runs;

internal static class RunStatus
{
  public const string Running = "running";
  public const string Succeeded = "succeeded";
  public const string Failed = "failed";
  public const string Canceled = "canceled";

  public static readonly FrozenSet<string> All = FrozenSet.Create(StringComparer.Ordinal, Running, Succeeded, Failed, Canceled);

  public static readonly FrozenSet<string> Terminal = FrozenSet.Create(StringComparer.Ordinal, Succeeded, Failed, Canceled);
}
