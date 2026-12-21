using System.Diagnostics.Metrics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Events;

internal sealed class EventStreamMetrics
{
  public const string SlowDisconnectsName = "taskflow.sse.slow_disconnects";

  private readonly Counter<long> _slowDisconnects;

  public EventStreamMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _slowDisconnects = meter.CreateCounter<long>(
      SlowDisconnectsName,
      unit: "{connection}",
      description: "Connections to /api/events/stream closed because the client did not read and its buffer filled up.");
  }

  public void SlowDisconnect() => _slowDisconnects.Add(1);
}
