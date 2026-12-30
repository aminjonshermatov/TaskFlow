using System.Diagnostics.Metrics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Templates;

public sealed class TemplateMetrics
{
  public const string RunsName = "taskflow.templates.runs";
  public const string SourceTag = "source";
  public const string SourceApi = "api";
  public const string SourceTrigger = "trigger";

  private readonly Counter<long> _runs;

  public TemplateMetrics(IMeterFactory meterFactory)
  {
    ArgumentNullException.ThrowIfNull(meterFactory);
    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    _runs = meter.CreateCounter<long>(RunsName, unit: "{run}", description: "Runs created from template versions, by source: api or trigger.");
  }

  public void RunCreated(string source) => _runs.Add(1, new KeyValuePair<string, object?>(SourceTag, source));
}
