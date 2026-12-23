using System.Diagnostics.Metrics;

using Microsoft.Extensions.Options;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Monitoring;

internal sealed class StateGauges
{
  public const string OldestQueuedAgeName = "taskflow.jobs.oldest_queued_age";
  public const string StuckRunningName = "taskflow.jobs.stuck_running";
  public const string WorkersAliveName = "taskflow.workers.alive";

  private readonly TimeProvider _timeProvider;
  private readonly TimeSpan _staleAfter;
  private StateSnapshot? _snapshot;

  public StateGauges(IMeterFactory meterFactory, IOptions<StateGaugesOptions> options, TimeProvider timeProvider)
  {
    _timeProvider = timeProvider;
    _staleAfter = options.Value.StaleAfter;

    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    meter.CreateObservableGauge(
      OldestQueuedAgeName,
      () => Observe(s => s.OldestQueuedAgeSeconds),
      unit: "s",
      description: "Age of the oldest queued job (since it was queued); 0 when none is queued. Absent while the snapshot from Postgres is stale.");
    meter.CreateObservableGauge(
      StuckRunningName,
      () => Observe(s => s.StuckRunning),
      unit: "{job}",
      description: "Running jobs whose current attempt started more than timeout + grace ago. Absent while the snapshot from Postgres is stale.");
    meter.CreateObservableGauge(
      WorkersAliveName,
      () => Observe(s => s.WorkersAlive),
      unit: "{worker}",
      description: "Workers whose last heartbeat is inside the alive window (coordinator clock). Absent while the snapshot from Postgres is stale.");
  }

  public void Update(StateSnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);

  private Measurement<T>[] Observe<T>(Func<StateSnapshot, T> value) where T : struct
  {
    var snapshot = Volatile.Read(ref _snapshot);
    if (snapshot is null || _timeProvider.GetUtcNow() - snapshot.TakenAt > _staleAfter)
    {
      return [];
    }
    return [new Measurement<T>(value(snapshot))];
  }
}
