using System.Diagnostics.Metrics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Triggers;

public sealed class TriggerMetrics
{
  public const string FiresName = "taskflow.triggers.fires";
  public const string MissedName = "taskflow.triggers.missed";
  public const string OutcomeTag = "outcome";

  private readonly Counter<long> _fires;
  private readonly Counter<long> _missed;

  public TriggerMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _fires = meter.CreateCounter<long>(
      FiresName,
      unit: "{fire}",
      description: "Trigger fires by outcome: created, skipped_overlap or failed.");
    _missed = meter.CreateCounter<long>(
      MissedName,
      unit: "{fire}",
      description: "Trigger occurrences that passed while no coordinator fired them; each such gap gets one fire.");
  }

  public void Fired(string outcome, int missed)
  {
    _fires.Add(1, new KeyValuePair<string, object?>(OutcomeTag, outcome));
    if (missed > 0)
    {
      _missed.Add(missed);
    }
  }
}
