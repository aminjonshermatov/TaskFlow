using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class RequestFingerprint
{
  public static byte[] Compute(SubmitJobHttpRequest request)
  {
    ArgumentNullException.ThrowIfNull(request);

    var hasMetadata = request.Name is not null || request.Description is not null || request.Tags is not null;
    var hasResources = request.Inputs is not null || request.Outputs is not null;
    var hasParams = request.Params is not null;
    var hasLimits = request.MemoryMiB is not null || request.CpuMillis is not null;
    var canonical = new Fingerprint(
        Version: request.Priority is not null ? 7 : request.HoldMinutes is not null ? 6 : hasLimits ? 5 : hasParams ? 4 : hasResources ? 3 : hasMetadata ? 2 : 1,
        Command: request.Command,
        StartAt: request.StartAt?.ToUniversalTime(),
        TimeoutSeconds: request.TimeoutSeconds,
        Retry: request.Retry is null
            ? null
            : new RetryV1(
                MaxAttempts: request.Retry.MaxAttempts,
                RetryOn: request.Retry.RetryOn is null
                    ? null
                    : [.. request.Retry.RetryOn.Order(StringComparer.Ordinal)],
                BackoffSeconds: request.Retry.BackoffSeconds),
        Name: request.Name,
        Description: request.Description,
        Tags: request.Tags is null ? null : [.. request.Tags.Order(StringComparer.Ordinal)],
        Inputs: request.Inputs is null ? null : [.. request.Inputs.Select(input => new InputV3(input.ResourceId, input.Path))],
        Outputs: request.Outputs is null ? null : [.. request.Outputs.Select(output => new OutputV3(output.Name, output.Path))],
        Params: request.Params is null ? null : ParamsV4(request.Params),
        MemoryMiB: request.MemoryMiB,
        CpuMillis: request.CpuMillis,
        HoldMinutes: request.HoldMinutes,
        Priority: request.Priority);

    var json = JsonSerializer.SerializeToUtf8Bytes(canonical, FingerprintJsonContext.Default.Fingerprint);
    return SHA256.HashData(json);
  }

  internal static string[][] ParamsV4(IReadOnlyDictionary<string, string> parameters) =>
    [.. parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new[] { pair.Key, pair.Value })];
}

internal sealed record Fingerprint(
  int Version,
  string Command,
  DateTimeOffset? StartAt,
  int TimeoutSeconds,
  RetryV1? Retry,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string? Name,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string? Description,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string[]? Tags,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  InputV3[]? Inputs = null,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  OutputV3[]? Outputs = null,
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

internal sealed record InputV3(Guid ResourceId, string? Path);

internal sealed record OutputV3(string Name, string Path);

internal sealed record RetryV1(
  int? MaxAttempts,
  string[]? RetryOn,
  int? BackoffSeconds);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Fingerprint))]
internal sealed partial class FingerprintJsonContext : JsonSerializerContext;
