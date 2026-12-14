using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class RequestFingerprint
{
  public const int SizeInBytes = SHA256.HashSizeInBytes;

  public static byte[] Compute(SubmitJobHttpRequest request)
  {
    ArgumentNullException.ThrowIfNull(request);

    var canonical = new FingerprintV1(
        Version: 1,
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
                BackoffSeconds: request.Retry.BackoffSeconds));

    var json = JsonSerializer.SerializeToUtf8Bytes(canonical, FingerprintJsonContext.Default.FingerprintV1);
    return SHA256.HashData(json);
  }
}

internal sealed record FingerprintV1(
  int Version,
  string Command,
  DateTimeOffset? StartAt,
  int TimeoutSeconds,
  RetryV1? Retry);

internal sealed record RetryV1(
  int? MaxAttempts,
  string[]? RetryOn,
  int? BackoffSeconds);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FingerprintV1))]
internal sealed partial class FingerprintJsonContext : JsonSerializerContext;
