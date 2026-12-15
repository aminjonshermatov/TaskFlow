using System.Text.Json.Nodes;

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
      });
  }

  private static List<JsonNode> StatusValues() =>
    [.. JobStatus.All.Order(StringComparer.Ordinal).Select(status => (JsonNode)JsonValue.Create(status))];
}
