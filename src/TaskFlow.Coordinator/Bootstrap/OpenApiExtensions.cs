using System.Text.Json.Nodes;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;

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

        options.AddOperationTransformer(DescribeLogStreamEventsAsync);
      });
  }

  private static async Task DescribeLogStreamEventsAsync(
    OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken ct)
  {
    if (operation.OperationId != JobLogStreamEndpoint.OperationId
        || context.Document is not { } document
        || operation.Responses?.TryGetValue("200", out var ok) is not true
        || ok.Content?.TryGetValue("text/event-stream", out var media) is not true
        || media is not OpenApiMediaType eventStream)
    {
      return;
    }

    List<IOpenApiSchema> events = [];
    foreach (var type in new[] { typeof(JobLogEventHttpResponse), typeof(JobLogEndHttpResponse), typeof(JobLogPingHttpResponse) })
    {
      document.AddComponent(type.Name, await context.GetOrCreateSchemaAsync(type, null, ct));
      events.Add(new OpenApiSchemaReference(type.Name, document));
    }

    eventStream.Schema = new OpenApiSchema { OneOf = events };
    if (ok is OpenApiResponse response)
    {
      response.Description =
        $"Server-sent events. `{JobLogStreamEndpoint.LogEvent}` → {nameof(JobLogEventHttpResponse)} (a batch of output lines); " +
        $"`{JobLogStreamEndpoint.EndEvent}` → {nameof(JobLogEndHttpResponse)} (the last event, the stream closes after it); " +
        $"`{JobLogStreamEndpoint.PingEvent}` → {nameof(JobLogPingHttpResponse)} (keep-alive, no data to show).";
    }
  }

  private static List<JsonNode> StatusValues() =>
    [.. JobStatus.All.Order(StringComparer.Ordinal).Select(status => (JsonNode)JsonValue.Create(status))];
}
