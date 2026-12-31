using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

using Microsoft.OpenApi;

using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Templates.Http;
using TaskFlow.Coordinator.Triggers.Http;

namespace TaskFlow.Coordinator.Bootstrap;

internal sealed record EnumProperty(string Member, IEnumerable<string> Values);

internal static class OpenApiEnums
{
  public static IReadOnlyDictionary<Type, EnumProperty[]> Properties { get; } = new Dictionary<Type, EnumProperty[]>
  {
    [typeof(JobHttpResponse)] =
    [
      new(nameof(JobHttpResponse.Status), JobStatus.All),
      new(nameof(JobHttpResponse.Priority), JobPriorityNames.All),
    ],
    [typeof(SubmitJobHttpRequest)] = [new(nameof(SubmitJobHttpRequest.Priority), JobPriorityNames.All)],
    [typeof(JobAttemptHttpResponse)] = [new(nameof(JobAttemptHttpResponse.Result), JobStatus.AttemptResults)],
    [typeof(JobUpdatedHttpResponse)] = [new(nameof(JobUpdatedHttpResponse.Status), JobStatus.All)],
    [typeof(JobLogEndHttpResponse)] =
    [
      new(nameof(JobLogEndHttpResponse.Status), JobStatus.Terminal),
      new(nameof(JobLogEndHttpResponse.Reason), JobLogStreamEndpoint.EndReasons),
    ],
    [typeof(JobLogLineHttpResponse)] = [new(nameof(JobLogLineHttpResponse.Stream), LogStreamNames.All)],
    [typeof(JobLogStreamLineHttpResponse)] = [new(nameof(JobLogStreamLineHttpResponse.Stream), LogStreamNames.All)],
    [typeof(RetryHttpRequest)] = [new(nameof(RetryHttpRequest.RetryOn), RetryOnNames.All)],
    [typeof(RetryHttpResponse)] = [new(nameof(RetryHttpResponse.RetryOn), RetryOnNames.All)],
    [typeof(RetryJobHttpRequest)] = [new(nameof(RetryJobHttpRequest.Downstream), RetryDownstreamNames.Names)],
    [typeof(SubmitRunTaskHttpRequest)] =
    [
      new(nameof(SubmitRunTaskHttpRequest.TriggerRule), TriggerRuleNames.All),
      new(nameof(SubmitRunTaskHttpRequest.Priority), JobPriorityNames.All),
    ],
    [typeof(SubmitRunHttpRequest)] = [new(nameof(SubmitRunHttpRequest.Priority), JobPriorityNames.All)],
    [typeof(TemplateDefinitionHttpRequest)] = [new(nameof(TemplateDefinitionHttpRequest.Priority), JobPriorityNames.All)],
    [typeof(RunTemplateHttpRequest)] = [new(nameof(RunTemplateHttpRequest.Priority), JobPriorityNames.All)],
    [typeof(TemplateTriggerHttpRequest)] = [new(nameof(TemplateTriggerHttpRequest.Priority), JobPriorityNames.All)],
    [typeof(RunTaskHttpResponse)] =
    [
      new(nameof(RunTaskHttpResponse.Status), JobStatus.All),
      new(nameof(RunTaskHttpResponse.TriggerRule), TriggerRuleNames.All),
    ],
    [typeof(RunHttpResponse)] =
    [
      new(nameof(RunHttpResponse.Status), RunStatus.All),
      new(nameof(RunHttpResponse.Priority), JobPriorityNames.All),
    ],
    [typeof(RunSummaryHttpResponse)] = [new(nameof(RunSummaryHttpResponse.Status), RunStatus.All)],
    [typeof(RunUpdatedHttpResponse)] = [new(nameof(RunUpdatedHttpResponse.Status), RunStatus.All)],
  };

  public static void Describe(OpenApiSchema schema, JsonTypeInfo typeInfo, IReadOnlyDictionary<Type, EnumProperty[]> table)
  {
    if (!table.TryGetValue(typeInfo.Type, out var enumProperties))
    {
      return;
    }

    foreach (var enumProperty in enumProperties)
    {
      var jsonName = JsonName(typeInfo, enumProperty.Member);
      if (schema.Properties?.TryGetValue(jsonName, out var property) is not true || property is not OpenApiSchema target)
      {
        throw Misconfigured(typeInfo.Type, enumProperty.Member, $"the schema has no inline property \"{jsonName}\"");
      }

      var values = StringSchema(target) ?? throw Misconfigured(
        typeInfo.Type, enumProperty.Member, "it is neither a string nor an array of inline string items");
      values.Enum = Nodes(enumProperty.Values, nullable: values.Type?.HasFlag(JsonSchemaType.Null) == true);
    }
  }

  public static List<JsonNode> Nodes(IEnumerable<string> values, bool nullable)
  {
    List<JsonNode> nodes = [.. values.Order(StringComparer.Ordinal).Select(value => (JsonNode)JsonValue.Create(value))];
    if (nullable)
    {
      nodes.Add(JsonNullSentinel.JsonNull);
    }
    return nodes;
  }

  private static string JsonName(JsonTypeInfo typeInfo, string member) =>
    typeInfo.Properties.FirstOrDefault(p => p.AttributeProvider is MemberInfo { } info && info.Name == member)?.Name
    ?? throw Misconfigured(typeInfo.Type, member, "it is not a serialized property of the type");

  private static OpenApiSchema? StringSchema(OpenApiSchema schema)
  {
    if (schema.Type?.HasFlag(JsonSchemaType.Array) == true)
    {
      return schema.Items is OpenApiSchema items && items.Type?.HasFlag(JsonSchemaType.String) == true ? items : null;
    }

    return schema.Type?.HasFlag(JsonSchemaType.String) == true ? schema : null;
  }

  private static InvalidOperationException Misconfigured(Type type, string member, string reason) =>
    new($"OpenAPI enum for {type.Name}.{member} cannot be described: {reason}. Update {nameof(OpenApiEnums)}.{nameof(Properties)}.");
}
