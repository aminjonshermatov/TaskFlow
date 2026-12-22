using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Sse;

namespace TaskFlow.Coordinator.Bootstrap;

internal static class OpenApiExtensions
{
  public const string DocumentTitle = "TaskFlow Coordinator API";

  private const string StatusName = "status";
  private const string SseItemSchemaPrefix = "SseItemOf";

  extension(IServiceCollection services)
  {
    public IServiceCollection AddTaskFlowOpenApi() =>
      services.AddOpenApi(options =>
      {
        options.AddSchemaTransformer((schema, context, _) =>
        {
          DescribeEnums(schema, context.JsonTypeInfo);
          MarkOmittedWhenNullAsOptional(schema, context.JsonTypeInfo);
          return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, _, _) =>
        {
          foreach (var parameter in operation.Parameters ?? [])
          {
            if (parameter is { In: ParameterLocation.Query, Name: StatusName, Schema: OpenApiSchema schema })
            {
              schema.Enum = EnumNodes(JobStatus.All, nullable: false);
            }
          }

          return Task.CompletedTask;
        });

        options.AddOperationTransformer(DescribeServerSentEventsAsync);

        options.AddDocumentTransformer((document, _, _) =>
        {
          document.Info.Title = DocumentTitle;
          RemoveSseItemSchemas(document);
          SortForStableDiffs(document);
          return Task.CompletedTask;
        });
      });
  }

  private static readonly Dictionary<(Type Type, string Property), IEnumerable<string>> EnumProperties = new()
  {
    [(typeof(JobHttpResponse), "status")] = JobStatus.All,
    [(typeof(JobAttemptHttpResponse), "result")] = JobStatus.Terminal,
    [(typeof(JobUpdatedHttpResponse), "status")] = JobStatus.All,
    [(typeof(JobLogEndHttpResponse), "status")] = JobStatus.Terminal,
    [(typeof(JobLogEndHttpResponse), "reason")] = JobLogStreamEndpoint.EndReasons,
    [(typeof(JobLogLineHttpResponse), "stream")] = LogStreamNames.All,
    [(typeof(JobLogStreamLineHttpResponse), "stream")] = LogStreamNames.All,
    [(typeof(RetryHttpRequest), "retryOn")] = RetryOnNames.All,
    [(typeof(RetryHttpResponse), "retryOn")] = RetryOnNames.All,
  };

  private static void DescribeEnums(OpenApiSchema schema, JsonTypeInfo typeInfo)
  {
    if (schema.Properties is not { } properties)
    {
      return;
    }

    foreach (var (name, property) in properties)
    {
      if (!EnumProperties.TryGetValue((typeInfo.Type, name), out var values) || property is not OpenApiSchema target)
      {
        continue;
      }

      var schemaWithValues = target.Items as OpenApiSchema ?? target;
      var nullable = schemaWithValues.Type?.HasFlag(JsonSchemaType.Null) == true;
      schemaWithValues.Enum = EnumNodes(values, nullable);
    }
  }

  private static void MarkOmittedWhenNullAsOptional(OpenApiSchema schema, JsonTypeInfo typeInfo)
  {
    if (schema.Required is not { Count: > 0 } required)
    {
      return;
    }

    foreach (var property in typeInfo.Properties)
    {
      var ignore = property.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), inherit: true)
        .OfType<JsonIgnoreAttribute>()
        .FirstOrDefault();
      if (ignore?.Condition is JsonIgnoreCondition.WhenWritingNull or JsonIgnoreCondition.WhenWritingDefault)
      {
        required.Remove(property.Name);
      }
    }
  }

  private static void RemoveSseItemSchemas(OpenApiDocument document)
  {
    if (document.Components?.Schemas is not { } schemas)
    {
      return;
    }

    foreach (var name in schemas.Keys.Where(key => key.StartsWith(SseItemSchemaPrefix, StringComparison.Ordinal)).ToList())
    {
      schemas.Remove(name);
    }
  }

  private static void SortForStableDiffs(OpenApiDocument document)
  {
    var paths = new OpenApiPaths();
    foreach (var (path, item) in document.Paths.OrderBy(entry => entry.Key, StringComparer.Ordinal))
    {
      paths.Add(path, item);
    }
    document.Paths = paths;

    if (document.Components?.Schemas is { } schemas)
    {
      document.Components.Schemas = schemas
        .OrderBy(entry => entry.Key, StringComparer.Ordinal)
        .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
    }
  }

  private sealed record SseEventDoc(string Event, Type Data, string Meaning);

  private static readonly Dictionary<string, SseEventDoc[]> ServerSentEvents = new()
  {
    [JobLogStreamEndpoint.OperationId] =
    [
      new(JobLogStreamEndpoint.LogEvent, typeof(JobLogEventHttpResponse), "a batch of output lines"),
      new(JobLogStreamEndpoint.EndEvent, typeof(JobLogEndHttpResponse), "the last event, the stream closes after it"),
      new(SseStream.PingEvent, typeof(SsePingHttpResponse), "keep-alive, no data to show"),
    ],
    [EventStreamEndpoint.OperationId] =
    [
      new(EventStreamEndpoint.JobUpdatedEvent, typeof(JobUpdatedHttpResponse),
        "a job changed its status; order across coordinators is not guaranteed, reload the job list on every (re)connect"),
      new(SseStream.PingEvent, typeof(SsePingHttpResponse), "keep-alive, no data to show"),
    ],
  };

  private static async Task DescribeServerSentEventsAsync(
    OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken ct)
  {
    if (operation.OperationId is not { } operationId
        || !ServerSentEvents.TryGetValue(operationId, out var events)
        || context.Document is not { } document
        || operation.Responses?.TryGetValue("200", out var ok) is not true
        || ok.Content?.TryGetValue("text/event-stream", out var media) is not true
        || media is not { } eventStream)
    {
      return;
    }

    List<IOpenApiSchema> schemas = [];
    foreach (var sse in events)
    {
      document.AddComponent(sse.Data.Name, await context.GetOrCreateSchemaAsync(sse.Data, null, ct));
      schemas.Add(new OpenApiSchemaReference(sse.Data.Name, document));
    }

    eventStream.Schema = new OpenApiSchema { OneOf = schemas };
    if (ok is OpenApiResponse response)
    {
      response.Description = "Server-sent events. " + string.Join("; ", events.Select(e => $"`{e.Event}` → {e.Data.Name} ({e.Meaning})")) + ".";
    }
  }

  private static List<JsonNode> EnumNodes(IEnumerable<string> values, bool nullable)
  {
    List<JsonNode> nodes = [.. values.Order(StringComparer.Ordinal).Select(value => (JsonNode)JsonValue.Create(value))];
    if (nullable)
    {
      nodes.Add(JsonNullSentinel.JsonNull);
    }
    return nodes;
  }
}
