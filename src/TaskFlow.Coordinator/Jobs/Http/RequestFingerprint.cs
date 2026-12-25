using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class RequestFingerprint
{
  public static byte[] Compute(SubmitJobHttpRequest request)
  {
    ArgumentNullException.ThrowIfNull(request);

    // Fields added in v1.30 enter the canonical form only when present, so a request without them hashes
    // exactly as in version 1 and replays of keys stored before v1.30 still match (spec §5.3).
    var hasMetadata = request.Name is not null || request.Description is not null || request.Tags is not null;
    var canonical = new Fingerprint(
        Version: hasMetadata ? 2 : 1,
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
        Tags: request.Tags is null ? null : [.. request.Tags.Order(StringComparer.Ordinal)]);

    var json = JsonSerializer.SerializeToUtf8Bytes(canonical, FingerprintJsonContext.Default.Fingerprint);
    return SHA256.HashData(json);
  }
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
  string[]? Tags);

internal sealed record RetryV1(
  int? MaxAttempts,
  string[]? RetryOn,
  int? BackoffSeconds);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Fingerprint))]
internal sealed partial class FingerprintJsonContext : JsonSerializerContext;
