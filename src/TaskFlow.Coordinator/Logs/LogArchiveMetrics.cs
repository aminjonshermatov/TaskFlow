using System.Diagnostics.Metrics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Logs;

internal sealed class LogArchiveMetrics
{
  public const string ArchivedBatchesName = "taskflow.logs.archived_batches";
  public const string ArchiveLagName = "taskflow.logs.archive_lag";

  public const string MovedAttemptsName = "taskflow.logs.moved_attempts";
  public const string OutcomeTag = "outcome";
  public const string MoveOk = "ok";
  public const string MoveFailed = "failed";

  private readonly Counter<long> _archivedBatches;
  private readonly Counter<long> _movedAttempts;
  private double _lagSeconds;

  public LogArchiveMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _archivedBatches = meter.CreateCounter<long>(
      ArchivedBatchesName,
      unit: "{batch}",
      description: "Log batches read from the log stream and written to the archive (repeats after a restart included).");
    _movedAttempts = meter.CreateCounter<long>(
      MovedAttemptsName,
      unit: "{attempt}",
      description: "Attempts whose log was moved from Postgres to the object storage, or failed to move.");
    meter.CreateObservableGauge(
      ArchiveLagName,
      () => Volatile.Read(ref _lagSeconds),
      unit: "s",
      description: "How far the archiver is behind: 0 when it has caught up, otherwise now minus the stream time of the oldest batch not inserted yet.");
  }

  public void Moved(string outcome) =>
    _movedAttempts.Add(1, new KeyValuePair<string, object?>(OutcomeTag, outcome));

  public void Archived(int batches, TimeSpan lag)
  {
    _archivedBatches.Add(batches);
    Volatile.Write(ref _lagSeconds, Math.Max(0, lag.TotalSeconds));
  }
}
