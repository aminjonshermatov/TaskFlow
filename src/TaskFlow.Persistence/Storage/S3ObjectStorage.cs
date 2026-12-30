using System.Net;

using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace TaskFlow.Persistence.Storage;

internal sealed class S3ObjectStorage(
  IAmazonS3 s3,
  [FromKeyedServices(StorageAudience.Public)] IAmazonS3 publicS3,
  IOptions<StorageOptions> options,
  TimeProvider timeProvider) : IObjectStorage
{
  private readonly StorageOptions _options = options.Value;

  public async Task EnsureBucketAsync(CancellationToken ct)
  {
    if (await AmazonS3Util.DoesS3BucketExistV2Async(s3, _options.Bucket, ct))
    {
      return;
    }
    try
    {
      await s3.PutBucketAsync(new PutBucketRequest { BucketName = _options.Bucket }, ct);
    }
    catch (AmazonS3Exception exception) when (exception.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
    {
    }
  }

  public async Task<bool> IsAvailableAsync(CancellationToken ct)
  {
    try
    {
      await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = _options.Bucket, MaxKeys = 1 }, ct);
      return true;
    }
    catch (Exception exception) when (exception is AmazonServiceException or HttpRequestException)
    {
      return false;
    }
  }

  public Task PutAsync(string key, Stream content, long length, CancellationToken ct)
  {
    var request = new PutObjectRequest
    {
      BucketName = _options.Bucket,
      Key = key,
      InputStream = content,
      AutoCloseStream = false,
    };
    request.Headers.ContentLength = length;
    return s3.PutObjectAsync(request, ct);
  }

  public async Task<Stream> OpenReadAsync(string key, CancellationToken ct)
  {
    try
    {
      var response = await s3.GetObjectAsync(_options.Bucket, key, ct);
      return new ObjectReadStream(response);
    }
    catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
    {
      throw new ObjectNotFoundException(key, exception);
    }
  }

  public async Task<byte[]> ReadRangeAsync(string key, long offset, int length, CancellationToken ct)
  {
    try
    {
      using var response = await s3.GetObjectAsync(new GetObjectRequest
      {
        BucketName = _options.Bucket,
        Key = key,
        ByteRange = new ByteRange(offset, offset + length - 1),
      }, ct);
      var content = new byte[length];
      await response.ResponseStream.ReadExactlyAsync(content, ct);
      return content;
    }
    catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
    {
      throw new ObjectNotFoundException(key, exception);
    }
    catch (Exception exception) when (exception is AmazonServiceException or AmazonClientException or HttpRequestException or IOException)
    {
      throw new StorageUnavailableException($"Object '{key}' was not read: {exception.Message}", exception);
    }
  }

  public async Task<ObjectInfo?> GetInfoAsync(string key, CancellationToken ct)
  {
    try
    {
      var metadata = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
      {
        BucketName = _options.Bucket,
        Key = key,
        ChecksumMode = ChecksumMode.ENABLED,
      }, ct);
      return new ObjectInfo(metadata.ContentLength, metadata.ChecksumSHA256);
    }
    catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
    {
      return null;
    }
  }

  public Task DeleteAsync(string key, CancellationToken ct) =>
    s3.DeleteObjectAsync(_options.Bucket, key, ct);

  public async Task<Uri> PresignAsync(string key, StorageAccess access, TimeSpan validFor, PresignOptions? options = null)
  {
    options ??= new PresignOptions();
    var endpoint = options.Audience == StorageAudience.Public ? _options.PublicEndpoint ?? _options.Endpoint : _options.Endpoint;
    var request = new GetPreSignedUrlRequest
    {
      BucketName = _options.Bucket,
      Key = key,
      Verb = access == StorageAccess.Write ? HttpVerb.PUT : HttpVerb.GET,
      Expires = timeProvider.GetUtcNow().UtcDateTime.Add(validFor),
      Protocol = endpoint?.Scheme == Uri.UriSchemeHttp ? Protocol.HTTP : Protocol.HTTPS,
    };
    if (options.Sha256Base64 is { } sha256)
    {
      request.Headers[StorageHeaders.ChecksumSha256] = sha256;
    }
    if (options.DownloadName is { } name)
    {
      request.ResponseHeaderOverrides.ContentDisposition = ContentDisposition(name);
    }
    var client = options.Audience == StorageAudience.Public ? publicS3 : s3;
    return new Uri(await client.GetPreSignedURLAsync(request));
  }

  private static string ContentDisposition(string name)
  {
    var ascii = new string([.. name.Select(c => c is >= ' ' and < (char)127 and not '"' and not '\\' ? c : '_')]);
    return $"attachment; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(name)}";
  }

  private sealed class ObjectReadStream(GetObjectResponse response) : Stream
  {
    private readonly Stream _inner = response.ResponseStream;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => response.ContentLength;

    public override long Position
    {
      get => _inner.Position;
      set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
      _inner.ReadAsync(buffer, cancellationToken);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
      _inner.ReadAsync(buffer, offset, count, cancellationToken);

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
      if (disposing)
      {
        response.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
