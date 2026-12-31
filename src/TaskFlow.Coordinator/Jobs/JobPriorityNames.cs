using System.Collections.Frozen;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Coordinator.Jobs;

public static class JobPriorityNames
{
  public const string Low = "low";
  public const string Normal = "normal";
  public const string High = "high";

  public static readonly FrozenSet<string> All = FrozenSet.Create(StringComparer.Ordinal, Low, Normal, High);

  public static JobPriority? Parse(string? name) => name switch
  {
    Low => JobPriority.Low,
    Normal => JobPriority.Normal,
    High => JobPriority.High,
    _ => null,
  };

  public static string ToName(JobPriority priority) => priority switch
  {
    JobPriority.Low => Low,
    JobPriority.Normal => Normal,
    JobPriority.High => High,
    _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, null),
  };

  public static string? ErrorOf(string? name) =>
    name is null || All.Contains(name) ? null : $"Unknown priority '{name}'. Allowed: {Low}, {Normal}, {High}.";
}
