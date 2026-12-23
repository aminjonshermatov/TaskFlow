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

  public const string ResultTag = "result";
  public const string ReasonTag = "reason";

  private static readonly double[] DurationBuckets =
    [0.01, 0.05, 0.1, 0.5, 1, 5, 10, 30, 60, 300, 600, 1800, 3600, 21600, 86400];

  private readonly Counter<long> _attemptsLost;
  private readonly Histogram<double> _duration;
  private readonly UpDownCounter<long> _busy;
  private readonly Counter<long> _logLinesDropped;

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
      description: "Attempts this worker is executing right now (0 or 1).");
    _logLinesDropped = meter.CreateCounter<long>(
      LogLinesDroppedName,
      unit: "{line}",
      description: "Job output lines that never reached the log stream: buffer (buffer full), send (batch not confirmed), flush (flush timed out).");
  }

  public void AttemptLost() => _attemptsLost.Add(1);

  public void Duration(TimeSpan duration, JobResult result) =>
    _duration.Record(duration.TotalSeconds, new KeyValuePair<string, object?>(ResultTag, ResultName(result)));

  public BusyScope Busy()
  {
    _busy.Add(1);
    return new BusyScope(_busy);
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
    _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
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
