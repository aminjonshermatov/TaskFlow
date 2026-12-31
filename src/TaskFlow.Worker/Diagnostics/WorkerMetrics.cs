using System.Diagnostics.Metrics;

using TaskFlow.Contracts.Jobs;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Worker.Diagnostics;

internal sealed class WorkerMetrics
{
  public const string AttemptsLostName = "taskflow.job.attempts_lost";
  public const string DurationName = "taskflow.job.duration";
  public const string BusyName = "taskflow.worker.busy";
  public const string LogLinesDroppedName = "taskflow.job.log_lines_dropped";
  public const string StartChecksName = "taskflow.worker.start_checks";
  public const string TransfersName = "taskflow.resources.transfers";
  public const string TransferBytesName = "taskflow.resources.transfer.bytes";
  public const string DirectionTag = "direction";
  public const string OutcomeTag = "outcome";
  public const string Download = "download";
  public const string Upload = "upload";
  public const string TransferOk = "ok";
  public const string TransferFailed = "failed";

  public const string CacheLookupsName = "taskflow.resources.cache.lookups";
  public const string CacheSizeName = "taskflow.resources.cache.size";
  public const string CacheHit = "hit";
  public const string CacheMiss = "miss";
  public const string CacheBypass = "bypass";

  public const string TerminalsName = "taskflow.worker.terminals";
  public const string HeldSandboxesName = "taskflow.worker.held_sandboxes";

  public const string ResultTag = "result";
  public const string ReasonTag = "reason";
  public const string VerdictTag = "verdict";
  public const string TimeoutVerdict = "timeout";

  private static readonly double[] DurationBuckets =
    [0.01, 0.05, 0.1, 0.5, 1, 5, 10, 30, 60, 300, 600, 1800, 3600, 21600, 86400];

  private readonly Counter<long> _attemptsLost;
  private readonly Histogram<double> _duration;
  private readonly UpDownCounter<long> _busy;
  private readonly Counter<long> _logLinesDropped;
  private readonly Counter<long> _startChecks;
  private readonly Counter<long> _transfers;
  private readonly Counter<long> _transferBytes;
  private readonly Counter<long> _cacheLookups;
  private readonly UpDownCounter<long> _cacheSize;
  private readonly UpDownCounter<long> _terminals;
  private readonly UpDownCounter<long> _heldSandboxes;

  public WorkerMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _attemptsLost = meter.CreateCounter<long>(
      AttemptsLostName,
      unit: "{attempt}",
      description: "Redelivered RunJob messages reported as AttemptLost instead of being executed.");
    _duration = meter.CreateHistogram(
      DurationName,
      unit: "s",
      description: "How long the process of an attempt ran, by the result the worker reported.",
      advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBuckets });
    _busy = meter.CreateUpDownCounter<long>(
      BusyName,
      unit: "{job}",
      description: "Attempts this worker is executing right now, at most its number of slots.");
    _logLinesDropped = meter.CreateCounter<long>(
      LogLinesDroppedName,
      unit: "{line}",
      description: "Job output lines that never reached the log stream: buffer (buffer full), send (batch not confirmed), flush (flush timed out).");
    _startChecks = meter.CreateCounter<long>(
      StartChecksName,
      unit: "{check}",
      description: "Answers of the saga to the check before an attempt starts: start, canceled, stale, or timeout when no answer came.");
    _transfers = meter.CreateCounter<long>(
      TransfersName,
      unit: "{transfer}",
      description: "Resource transfers of attempts: inputs downloaded before the command, outputs uploaded after it, by outcome.");
    _transferBytes = meter.CreateCounter<long>(
      TransferBytesName,
      unit: "By",
      description: "Bytes of resources transferred by attempts.");
    _cacheLookups = meter.CreateCounter<long>(
      CacheLookupsName,
      unit: "{lookup}",
      description: "Inputs looked up in the worker's resource cache: hit, miss (downloaded and stored) or bypass (downloaded, no room to store).");
    _cacheSize = meter.CreateUpDownCounter<long>(
      CacheSizeName,
      unit: "By",
      description: "Bytes of the worker's resource cache, downloads in progress included.");
    _terminals = meter.CreateUpDownCounter<long>(
      TerminalsName,
      unit: "{session}",
      description: "Terminal sessions open on this worker right now.");
    _heldSandboxes = meter.CreateUpDownCounter<long>(
      HeldSandboxesName,
      unit: "{sandbox}",
      description: "Sandboxes of failed attempts held for debugging on this worker right now.");
  }

  public void SandboxHeld(int change) => _heldSandboxes.Add(change);

  public void AttemptLost() => _attemptsLost.Add(1);

  public void Transfer(string direction, string outcome, long bytes = 0)
  {
    _transfers.Add(1, new KeyValuePair<string, object?>(DirectionTag, direction), new KeyValuePair<string, object?>(OutcomeTag, outcome));
    if (bytes > 0)
    {
      TransferBytes(direction, bytes);
    }
  }

  public void TransferBytes(string direction, long bytes) =>
    _transferBytes.Add(bytes, new KeyValuePair<string, object?>(DirectionTag, direction));

  public void CacheLookup(string outcome) =>
    _cacheLookups.Add(1, new KeyValuePair<string, object?>(OutcomeTag, outcome));

  public void CacheResized(long bytes) => _cacheSize.Add(bytes);

  public void StartCheck(AttemptStartVerdict verdict) => StartCheck(VerdictName(verdict));

  public void StartCheckTimedOut() => StartCheck(TimeoutVerdict);

  private void StartCheck(string verdict) =>
    _startChecks.Add(1, new KeyValuePair<string, object?>(VerdictTag, verdict));

  public void Duration(TimeSpan duration, JobResult result) =>
    _duration.Record(duration.TotalSeconds, new KeyValuePair<string, object?>(ResultTag, ResultName(result)));

  public BusyScope Busy()
  {
    _busy.Add(1);
    return new BusyScope(_busy);
  }

  public BusyScope Terminal()
  {
    _terminals.Add(1);
    return new BusyScope(_terminals);
  }

  public void LogLinesDropped(long lines, LogDropReason reason)
  {
    if (lines > 0)
    {
      _logLinesDropped.Add(lines, new KeyValuePair<string, object?>(ReasonTag, ReasonName(reason)));
    }
  }

  internal static string ResultName(JobResult result) => result switch
  {
    JobResult.Succeeded => "succeeded",
    JobResult.Failed => "failed",
    JobResult.TimedOut => "timed_out",
    JobResult.Canceled => "canceled",
    JobResult.Lost => "lost",
    JobResult.OutOfMemory => "out_of_memory",
    _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
  };

  internal static string VerdictName(AttemptStartVerdict verdict) => verdict switch
  {
    AttemptStartVerdict.Start => "start",
    AttemptStartVerdict.Canceled => "canceled",
    AttemptStartVerdict.Stale => "stale",
    _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, null),
  };

  internal static string ReasonName(LogDropReason reason) => reason switch
  {
    LogDropReason.Buffer => "buffer",
    LogDropReason.Send => "send",
    LogDropReason.Flush => "flush",
    _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
  };

  public readonly struct BusyScope(UpDownCounter<long> busy) : IDisposable
  {
    public void Dispose() => busy.Add(-1);
  }
}

internal enum LogDropReason
{
  Buffer,
  Send,
  Flush,
}
