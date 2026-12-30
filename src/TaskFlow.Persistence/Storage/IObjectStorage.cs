namespace TaskFlow.Persistence.Storage;

public enum StorageAccess
{
  Read = 1,
  Write = 2,
}

public enum StorageAudience
{
  Internal = 1,
  Public = 2,
}

public sealed record PresignOptions(
  StorageAudience Audience = StorageAudience.Internal,
  string? Sha256Base64 = null,
  string? DownloadName = null);

public sealed record ObjectInfo(long Size, string? Sha256Base64);

public static class StorageHeaders
{
  public const string ChecksumSha256 = "x-amz-checksum-sha256";
}

public interface IObjectStorage
{
  Task EnsureBucketAsync(CancellationToken ct);

  Task<bool> IsAvailableAsync(CancellationToken ct);

  Task PutAsync(string key, Stream content, long length, CancellationToken ct);

  Task<Stream> OpenReadAsync(string key, CancellationToken ct);

  Task<byte[]> ReadRangeAsync(string key, long offset, int length, CancellationToken ct);

  Task<ObjectInfo?> GetInfoAsync(string key, CancellationToken ct);

  Task DeleteAsync(string key, CancellationToken ct);

  Task<Uri> PresignAsync(string key, StorageAccess access, TimeSpan validFor, PresignOptions? options = null);
}

public sealed class StorageUnavailableException(string message, Exception inner) : Exception(message, inner);

public sealed class ObjectNotFoundException(string key, Exception inner)
  : Exception($"Object '{key}' does not exist.", inner)
{
  public string Key { get; } = key;
}
