using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection.Extensions;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Runs;

public sealed class RunMetrics
{
  public const string SubmittedName = "taskflow.runs.submitted";
  public const string FinishedName = "taskflow.runs.finished";
  public const string DurationName = "taskflow.run.duration";

  public const string StatusTag = "status";

  private static readonly double[] DurationBuckets =
    [1, 5, 10, 30, 60, 120, 300, 600, 1800, 3600, 7200, 21600, 43200, 86400];

  private readonly Counter<long> _submitted;
  private readonly Counter<long> _finished;
  private readonly Histogram<double> _duration;

  public RunMetrics(IMeterFactory meterFactory)
  {
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _submitted = meter.CreateCounter<long>(
      SubmittedName,
      unit: "{run}",
      description: "Runs created by POST /api/runs (201); replays of an Idempotency-Key are not counted.");
    _finished = meter.CreateCounter<long>(
      FinishedName,
      unit: "{run}",
      description: "Runs that reached a terminal status, by status.");
    _duration = meter.CreateHistogram(
      DurationName,
      unit: "s",
      description: "From runs.created_at to finished_at, by terminal status.",
      advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBuckets });
  }

  public void Submitted() => _submitted.Add(1);

  public void Finished(string status, TimeSpan duration)
  {
    var tag = new KeyValuePair<string, object?>(StatusTag, status);
    _finished.Add(1, tag);
    _duration.Record(Math.Max(0, duration.TotalSeconds), tag);
  }
}

public static class RunMetricsServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddRunMetrics()
    {
      services.TryAddSingleton<RunMetrics>();
      return services;
    }
  }
}
