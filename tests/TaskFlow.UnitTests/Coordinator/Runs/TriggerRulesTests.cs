using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Runs;

namespace TaskFlow.UnitTests.Coordinator.Runs;

public sealed class TriggerRulesTests
{
  private const string? Running = null;

  public static TheoryData<TriggerRule, string?[], string> Cases => new()
  {
    { TriggerRule.AllSuccess, ["succeeded", Running], "Wait" },
    { TriggerRule.AllSuccess, ["failed", Running], "Wait" },
    { TriggerRule.AllSuccess, ["succeeded", "succeeded"], "Start" },
    { TriggerRule.AllSuccess, ["succeeded", "upstream_failed"], "Skip" },
    { TriggerRule.AllSuccess, ["succeeded", "canceled"], "Skip" },

    { TriggerRule.AllDone, ["failed", Running], "Wait" },
    { TriggerRule.AllDone, ["failed", "upstream_failed"], "Start" },
    { TriggerRule.AllDone, ["canceled", "lost"], "Start" },

    { TriggerRule.AnySuccess, ["succeeded", Running], "Start" },
    { TriggerRule.AnySuccess, ["failed", Running], "Wait" },
    { TriggerRule.AnySuccess, ["failed", "upstream_failed"], "Skip" },
    { TriggerRule.AnySuccess, ["timed_out", "succeeded"], "Start" },

    { TriggerRule.AnyDone, [Running, Running], "Wait" },
    { TriggerRule.AnyDone, ["failed", Running], "Start" },
    { TriggerRule.AnyDone, [Running, "upstream_failed"], "Start" },
  };

  [Theory]
  [MemberData(nameof(Cases))]
  public void Decides_from_the_parent_statuses_known_so_far(TriggerRule rule, string?[] parents, string expected) =>
    Assert.Equal(expected, TriggerRules.Decide(rule, parents).ToString());
}
