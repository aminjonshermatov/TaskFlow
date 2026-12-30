using System.Collections.Frozen;

namespace TaskFlow.Coordinator.Jobs;

internal static class JobStatus
{
  public const string Scheduled = "scheduled";
  public const string Queued = "queued";
  public const string Running = "running";
  public const string Succeeded = "succeeded";
  public const string Failed = "failed";
  public const string TimedOut = "timed_out";
  public const string OutOfMemory = "out_of_memory";
  public const string Lost = "lost";
  public const string Retrying = "retrying";
  public const string Canceled = "canceled";
  public const string Blocked = "blocked";
  public const string UpstreamFailed = "upstream_failed";

  public static readonly FrozenSet<string> All = FrozenSet.Create(
    StringComparer.Ordinal,
    Blocked, Scheduled, Queued, Running, Succeeded, Failed, TimedOut, OutOfMemory, Lost, Retrying, Canceled, UpstreamFailed);

  public static readonly FrozenSet<string> Terminal = FrozenSet.Create(
    StringComparer.Ordinal,
    Succeeded, Failed, TimedOut, OutOfMemory, Lost, Canceled, UpstreamFailed);

  public static readonly FrozenSet<string> Retryable = FrozenSet.Create(
    StringComparer.Ordinal,
    Failed, TimedOut, OutOfMemory, Lost);

  public static readonly FrozenSet<string> AttemptResults = FrozenSet.Create(
    StringComparer.Ordinal,
    Succeeded, Failed, TimedOut, OutOfMemory, Lost, Canceled);
}
