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
        TriggerRule: task.TriggerRule,
        Inputs: task.Inputs is null ? null : [.. task.Inputs.Select(input => new RunInputFingerprintV1(input.ResourceId, input.Path))],
        Outputs: task.Outputs is null ? null : [.. task.Outputs.Select(output => new RunOutputFingerprintV1(output.Name, output.Path))],
        ParentOutputsMode: task.ParentOutputs is { ValueKind: JsonValueKind.String } mode ? mode.GetString() : null,
        ParentOutputsList: task.ParentOutputs is { ValueKind: JsonValueKind.Array } list
          ? [.. list.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : item.GetRawText())]
          : null,
        Params: task.Params is null ? null : Jobs.Http.RequestFingerprint.ParamsV4(task.Params),
        MemoryMiB: task.MemoryMiB,
        CpuMillis: task.CpuMillis,
        HoldMinutes: task.HoldMinutes,
        Priority: task.Priority))],
      Priority: request.Priority);

    return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical, RunFingerprintJsonContext.Default.RunFingerprintV1));
  }
}

internal sealed record RunFingerprintV1(
  int Version,
  string? Name,
  RunTaskFingerprintV1[] Tasks,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string? Priority = null);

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
  string? TriggerRule,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  RunInputFingerprintV1[]? Inputs = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  RunOutputFingerprintV1[]? Outputs = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string? ParentOutputsMode = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string[]? ParentOutputsList = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string[][]? Params = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  int? MemoryMiB = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  int? CpuMillis = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  int? HoldMinutes = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string? Priority = null);

internal sealed record RunInputFingerprintV1(Guid ResourceId, string? Path);

internal sealed record RunOutputFingerprintV1(string Name, string Path);

internal sealed record RunRetryFingerprintV1(int? MaxAttempts, string[]? RetryOn, int? BackoffSeconds);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RunFingerprintV1))]
internal sealed partial class RunFingerprintJsonContext : JsonSerializerContext;
