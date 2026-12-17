using System.Diagnostics.Metrics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Worker.Diagnostics;

internal sealed class WorkerMetrics
{
  public const string AttemptsLostName = "taskflow.job.attempts_lost";

  private readonly Counter<long> _attemptsLost;

  public WorkerMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _attemptsLost = meter.CreateCounter<long>(
      AttemptsLostName,
      unit: "{attempt}",
      description: "Redelivered RunJob messages reported as AttemptLost instead of being executed.");
  }

  public void AttemptLost() => _attemptsLost.Add(1);
}
