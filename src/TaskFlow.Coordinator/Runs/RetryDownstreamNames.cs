using System.Collections.Frozen;

using TaskFlow.Contracts.Runs;

namespace TaskFlow.Coordinator.Runs;

public static class RetryDownstreamNames
{
  public const string Skipped = "skipped";
  public const string All = "all";

  public static readonly FrozenSet<string> Names = FrozenSet.Create(StringComparer.Ordinal, Skipped, All);

  public static RetryDownstream? Parse(string? name) => name switch
  {
    null or Skipped => RetryDownstream.Skipped,
    All => RetryDownstream.All,
    _ => null,
  };
}
