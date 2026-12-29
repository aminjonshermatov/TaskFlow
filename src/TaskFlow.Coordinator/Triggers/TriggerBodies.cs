using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskFlow.Coordinator.Triggers;

internal static class TriggerBodies
{
  public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
  {
    NumberHandling = JsonNumberHandling.Strict,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
  };

  public static string Write<T>(T body) => JsonSerializer.Serialize(body, Options);

  public static T Read<T>(string json) =>
    JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("The trigger body is empty.");
}
