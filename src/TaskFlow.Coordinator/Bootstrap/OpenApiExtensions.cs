using System.Text.Json.Nodes;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Sse;

namespace TaskFlow.Coordinator.Bootstrap;

internal static class OpenApiExtensions
{
  private const string StatusName = "status";

  extension(IServiceCollection services)
  {
    public IServiceCollection AddTaskFlowOpenApi() =>
      services.AddOpenApi(options =>
      {
        options.AddSchemaTransformer((schema, context, _) =>
        {
          if (context.JsonTypeInfo.Type == typeof(JobHttpResponse)
              && schema.Properties is { } properties
              && properties.TryGetValue(StatusName, out var status)
              && status is OpenApiSchema statusSchema)
          {
            statusSchema.Enum = StatusValues();
          }

          return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, _, _) =>
        {
          foreach (var parameter in operation.Parameters ?? [])
          {
            if (parameter is { In: ParameterLocation.Query, Name: StatusName, Schema: OpenApiSchema schema })
            {
              schema.Enum = StatusValues();
            }
          }

          return Task.CompletedTask;
        });

        options.AddOperationTransformer(DescribeServerSentEventsAsync);
      });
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

  private static List<JsonNode> StatusValues() =>
    [.. JobStatus.All.Order(StringComparer.Ordinal).Select(status => (JsonNode)JsonValue.Create(status))];
}
