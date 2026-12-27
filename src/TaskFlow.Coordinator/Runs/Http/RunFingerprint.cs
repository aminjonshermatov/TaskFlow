using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskFlow.Coordinator.Runs.Http;

public static class RunFingerprint
{
  public static byte[] Compute(SubmitRunHttpRequest request)
  {
    ArgumentNullException.ThrowIfNull(request);

    var canonical = new RunFingerprintV1(
      Version: 1,
      Name: request.Name,
      Tasks: [.. (request.Tasks ?? []).Select(task => new RunTaskFingerprintV1(
        Key: task.Key,
        Command: task.Command,
        StartAt: task.StartAt?.ToUniversalTime(),
        TimeoutSeconds: task.TimeoutSeconds,
        Retry: task.Retry is null
          ? null
          : new RunRetryFingerprintV1(
            task.Retry.MaxAttempts,
            task.Retry.RetryOn is null ? null : [.. task.Retry.RetryOn.Order(StringComparer.Ordinal)],
            task.Retry.BackoffSeconds),
        Name: task.Name,
        Description: task.Description,
        Tags: task.Tags is null ? null : [.. task.Tags.Order(StringComparer.Ordinal)],
        DependsOn: task.DependsOn is null ? null : [.. task.DependsOn.Order(StringComparer.Ordinal)],
        TriggerRule: task.TriggerRule))]);

    return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical, RunFingerprintJsonContext.Default.RunFingerprintV1));
  }
}

internal sealed record RunFingerprintV1(int Version, string? Name, RunTaskFingerprintV1[] Tasks);

internal sealed record RunTaskFingerprintV1(
  string Key,
  string Command,
  DateTimeOffset? StartAt,
  int TimeoutSeconds,
  RunRetryFingerprintV1? Retry,
  string? Name,
  string? Description,
  string[]? Tags,
  string[]? DependsOn,
  string? TriggerRule);

internal sealed record RunRetryFingerprintV1(int? MaxAttempts, string[]? RetryOn, int? BackoffSeconds);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RunFingerprintV1))]
internal sealed partial class RunFingerprintJsonContext : JsonSerializerContext;
