using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection.Extensions;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Jobs;

public sealed class JobMetrics
{
  public const string SubmittedName = "taskflow.jobs.submitted";
  public const string IdempotentReplaysName = "taskflow.jobs.idempotent_replays";
  public const string DispatchedName = "taskflow.jobs.dispatched";
  public const string FinishedName = "taskflow.jobs.finished";
  public const string ScheduleLagName = "taskflow.job.schedule_lag";
  public const string AttemptsOverdueName = "taskflow.job.attempts_overdue";
  public const string ManualRetriesName = "taskflow.jobs.manual_retries";

  public const string ResultTag = "result";
  public const string StatusTag = "status";
  public const string Replayed = "replayed";
  public const string Mismatch = "mismatch";

  private static readonly double[] ScheduleLagBuckets =
    [0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120, 300, 600, 1800, 3600];

  private readonly Counter<long> _submitted;
  private readonly Counter<long> _idempotentReplays;
  private readonly Counter<long> _dispatched;
  private readonly Counter<long> _finished;
  private readonly Counter<long> _attemptsOverdue;
  private readonly Counter<long> _manualRetries;
  private readonly Histogram<double> _scheduleLag;

  public JobMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _submitted = meter.CreateCounter<long>(
      SubmittedName,
      unit: "{job}",
      description: "Jobs created by POST /api/jobs (201); replays of an Idempotency-Key are not counted.");
    _idempotentReplays = meter.CreateCounter<long>(
      IdempotentReplaysName,
      unit: "{request}",
      description: "POST /api/jobs with an already used Idempotency-Key: replayed (200) or mismatch (422).");
    _dispatched = meter.CreateCounter<long>(
      DispatchedName,
      unit: "{job}",
      description: "JobDue messages committed by the Dispatcher: the first start and every retry after backoff.");
    _finished = meter.CreateCounter<long>(
      FinishedName,
      unit: "{job}",
      description: "Entries into a terminal status, by status; a job retried by hand is counted again.");
    _attemptsOverdue = meter.CreateCounter<long>(
      AttemptsOverdueName,
      unit: "{attempt}",
      description: "Attempts with no result timeout + grace after they started, marked lost by the saga.");
    _manualRetries = meter.CreateCounter<long>(
      ManualRetriesName,
      unit: "{job}",
      description: "Manual retries accepted by the saga, by the status the job was retried from.");
    _scheduleLag = meter.CreateHistogram(
      ScheduleLagName,
      unit: "s",
      description: "From jobs.start_at to started_at of the first attempt (worker clock); clock skew below zero is recorded as 0.",
      advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = ScheduleLagBuckets });
  }

  public void Submitted() => _submitted.Add(1);

  public void IdempotentReplay(string result) =>
    _idempotentReplays.Add(1, new KeyValuePair<string, object?>(ResultTag, result));

  public void Dispatched(int jobs) => _dispatched.Add(jobs);

  public void Finished(string status) =>
    _finished.Add(1, new KeyValuePair<string, object?>(ResultTag, status));

  public void AttemptOverdue() => _attemptsOverdue.Add(1);

  public void ManualRetry(string status) =>
    _manualRetries.Add(1, new KeyValuePair<string, object?>(StatusTag, status));

  public void ScheduleLag(TimeSpan lag) => _scheduleLag.Record(Math.Max(0, lag.TotalSeconds));
}

public static class JobMetricsServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddJobMetrics()
    {
      services.TryAddSingleton<JobMetrics>();
      return services;
    }
  }
}
