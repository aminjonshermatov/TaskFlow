using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;

namespace TaskFlow.Coordinator.Runs;

internal enum TriggerDecision
{
  Wait,
  Start,
  Skip
}

internal static class TriggerRules
{
  public static TriggerDecision Decide(TriggerRule rule, IReadOnlyCollection<string?> parentStatuses)
  {
    var running = parentStatuses.Any(status => status is null);
    var anySucceeded = parentStatuses.Any(status => status == JobStatus.Succeeded);
    return rule switch
    {
      TriggerRule.AllSuccess when running => TriggerDecision.Wait,
      TriggerRule.AllSuccess => parentStatuses.All(status => status == JobStatus.Succeeded) ? TriggerDecision.Start : TriggerDecision.Skip,
      TriggerRule.AllDone => running ? TriggerDecision.Wait : TriggerDecision.Start,
      TriggerRule.AnySuccess when anySucceeded => TriggerDecision.Start,
      TriggerRule.AnySuccess => running ? TriggerDecision.Wait : TriggerDecision.Skip,
      TriggerRule.AnyDone => parentStatuses.Any(status => status is not null) ? TriggerDecision.Start : TriggerDecision.Wait,
      _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null),
    };
  }
}
