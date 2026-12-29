using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Sse;

namespace TaskFlow.Coordinator.Bootstrap;

internal static class OpenApiExtensions
{
  public const string DocumentTitle = "TaskFlow Coordinator API";
  public const string SseEventsExtension = "x-sse-events";

  private const string StatusName = "status";
  private const string SseItemSchemaPrefix = "SseItemOf";

  extension(IServiceCollection services)
  {
    public IServiceCollection AddTaskFlowOpenApi() =>
      services.AddOpenApi(options =>
      {
        options.AddSchemaTransformer((schema, context, _) =>
        {
          OpenApiEnums.Describe(schema, context.JsonTypeInfo, OpenApiEnums.Properties);
          MarkOmittedWhenNullAsOptional(schema, context.JsonTypeInfo);
          DescribeParentOutputs(schema, context.JsonTypeInfo);
          return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
          IEnumerable<string> statuses = context.Description.RelativePath?.StartsWith("api/resources", StringComparison.Ordinal) == true
            ? ResourceStatus.All
            : JobStatus.All;
          foreach (var parameter in operation.Parameters ?? [])
          {
            if (parameter is { In: ParameterLocation.Query, Name: StatusName, Schema: OpenApiSchema schema })
            {
              var values = schema.Items as OpenApiSchema ?? schema;
              values.Enum = OpenApiEnums.Nodes(statuses, nullable: false);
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

  private static void DescribeParentOutputs(OpenApiSchema schema, JsonTypeInfo typeInfo)
  {
    if (typeInfo.Type != typeof(SubmitRunTaskHttpRequest)
      || typeInfo.Properties.FirstOrDefault(property => property.PropertyType == typeof(JsonElement?)) is not { } property
      || schema.Properties?.TryGetValue(property.Name, out var existing) != true
      || existing is not OpenApiSchema parentOutputs)
    {
      return;
    }

    parentOutputs.Type = null;
    parentOutputs.OneOf =
    [
      new OpenApiSchema
      {
        Type = JsonSchemaType.String,
        Enum = OpenApiEnums.Nodes([ParentOutputSelection.All, ParentOutputSelection.None], nullable: false),
      },
      new OpenApiSchema
      {
        Type = JsonSchemaType.Array,
        Items = new OpenApiSchema { Type = JsonSchemaType.String },
      },
    ];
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
      new(EventStreamEndpoint.RunUpdatedEvent, typeof(RunUpdatedHttpResponse),
        "a run changed its status; reload the run on every (re)connect"),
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
    eventStream.Extensions ??= new Dictionary<string, IOpenApiExtension>();
    eventStream.Extensions[SseEventsExtension] = new JsonNodeExtension(
      new JsonObject(events.Select(e => KeyValuePair.Create(e.Event, (JsonNode?)JsonValue.Create(e.Data.Name)))));
    if (ok is OpenApiResponse response)
    {
      response.Description = "Server-sent events. " + string.Join("; ", events.Select(e => $"`{e.Event}` → {e.Data.Name} ({e.Meaning})")) + ".";
    }
  }
}
