using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskFlow.Coordinator.Templates;

internal static class TemplateJson
{
  private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
  {
    NumberHandling = JsonNumberHandling.Strict,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
  };

  public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

  public static T Read<T>(string json) =>
    JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("The stored template document is empty.");
}
