using System.Collections.Frozen;

using TaskFlow.Contracts.Runs;

namespace TaskFlow.Coordinator.Runs;

public static class TriggerRuleNames
{
  public const string AllSuccess = "all_success";
  public const string AllDone = "all_done";
  public const string AnySuccess = "any_success";
  public const string AnyDone = "any_done";

  public static readonly FrozenSet<string> All = FrozenSet.Create(StringComparer.Ordinal, AllSuccess, AllDone, AnySuccess, AnyDone);

  public static TriggerRule? Parse(string? name) => name switch
  {
    AllSuccess => TriggerRule.AllSuccess,
    AllDone => TriggerRule.AllDone,
    AnySuccess => TriggerRule.AnySuccess,
    AnyDone => TriggerRule.AnyDone,
    _ => null,
  };

  public static string ToName(TriggerRule rule) => rule switch
  {
    TriggerRule.AllSuccess => AllSuccess,
    TriggerRule.AllDone => AllDone,
    TriggerRule.AnySuccess => AnySuccess,
    TriggerRule.AnyDone => AnyDone,
    _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null),
  };
}
