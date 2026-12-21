using System.Diagnostics.Metrics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Logs;

internal sealed class LogArchiveMetrics
{
  public const string ArchivedBatchesName = "taskflow.logs.archived_batches";
  public const string ArchiveLagName = "taskflow.logs.archive_lag";

  private readonly Counter<long> _archivedBatches;
  private double _lagSeconds;

  public LogArchiveMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _archivedBatches = meter.CreateCounter<long>(
      ArchivedBatchesName,
      unit: "{batch}",
      description: "Log batches read from the log stream and written to the archive (repeats after a restart included).");
    meter.CreateObservableGauge(
      ArchiveLagName,
      () => Volatile.Read(ref _lagSeconds),
      unit: "s",
      description: "How far the archiver is behind: 0 when it has caught up, otherwise now minus the stream time of the oldest batch not inserted yet.");
  }

  public void Archived(int batches, TimeSpan lag)
  {
    _archivedBatches.Add(batches);
    Volatile.Write(ref _lagSeconds, Math.Max(0, lag.TotalSeconds));
  }
}
