using System.Net;
using System.Security.Cryptography;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.IntegrationTests.Persistence;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ObjectStorageTests(InfraFixture infra)
{
  private static readonly TimeSpan ValidFor = TimeSpan.FromMinutes(5);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static string NewKey() => $"tests/{Guid.CreateVersion7()}";

  private static byte[] RandomBytes(int length) => RandomNumberGenerator.GetBytes(length);

  private static async Task<byte[]> ReadAllAsync(Stream stream)
  {
    using var copy = new MemoryStream();
    await stream.CopyToAsync(copy, Ct);
    return copy.ToArray();
  }

  private static IObjectStorage Storage(IHost host) => host.Services.GetRequiredService<IObjectStorage>();

  [Fact]
  public async Task Stored_object_is_read_back_directly_and_through_a_presigned_url()
  {
    using var host = infra.CreateStorageHost();
    var storage = Storage(host);
    var key = NewKey();
    var bytes = RandomBytes(3 * 1024 * 1024 + 17);

    await using (var content = new MemoryStream(bytes))
    {
      await storage.PutAsync(key, content, bytes.Length, Ct);
    }

    await using (var read = await storage.OpenReadAsync(key, Ct))
    {
      Assert.Equal(bytes, await ReadAllAsync(read));
    }
    using var http = new HttpClient();
    var url = await storage.PresignAsync(key, StorageAccess.Read, ValidFor);
    Assert.Equal(bytes, await http.GetByteArrayAsync(url, Ct));
  }

  [Fact]
  public async Task Presigned_put_uploads_an_object_without_the_storage_keys()
  {
    using var host = infra.CreateStorageHost();
    var storage = Storage(host);
    var key = NewKey();
    var bytes = RandomBytes(64 * 1024);
    using var http = new HttpClient();

    var url = await storage.PresignAsync(key, StorageAccess.Write, ValidFor);
    using var put = await http.PutAsync(url, new ByteArrayContent(bytes), Ct);

    Assert.Equal(HttpStatusCode.OK, put.StatusCode);
    await using var read = await storage.OpenReadAsync(key, Ct);
    Assert.Equal(bytes, await ReadAllAsync(read));
  }

  [Fact]
  public async Task Presigned_put_with_a_checksum_accepts_only_that_content_and_the_storage_reports_it()
  {
    using var host = infra.CreateStorageHost();
    var storage = Storage(host);
    var key = NewKey();
    var bytes = RandomBytes(10_000);
    var sha256 = Convert.ToBase64String(SHA256.HashData(bytes));
    using var http = new HttpClient();
    var url = await storage.PresignAsync(key, StorageAccess.Write, ValidFor, new PresignOptions(Sha256Base64: sha256));

    async Task<HttpStatusCode> PutAsync(byte[] content, string? checksum)
    {
      using var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(content) };
      if (checksum is not null)
      {
        request.Headers.TryAddWithoutValidation(StorageHeaders.ChecksumSha256, checksum);
      }
      using var response = await http.SendAsync(request, Ct);
      return response.StatusCode;
    }

    Assert.Equal(HttpStatusCode.BadRequest, await PutAsync(RandomBytes(10_000), sha256));
    Assert.Equal(HttpStatusCode.Forbidden, await PutAsync(bytes, checksum: null));
    Assert.Null(await storage.GetInfoAsync(key, Ct));
    Assert.Equal(HttpStatusCode.OK, await PutAsync(bytes, sha256));
    Assert.Equal(new ObjectInfo(bytes.Length, sha256), await storage.GetInfoAsync(key, Ct));
  }

  [Fact]
  public async Task Presigned_get_names_the_download_and_a_public_endpoint_is_used_for_the_public_audience()
  {
    var settings = new Dictionary<string, string?>(infra.StorageSettings())
    {
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.PublicEndpoint)}"] = "http://storage.example:9000",
    };
    using var host = infra.CreateStorageHost(settings);
    var storage = Storage(host);
    var key = NewKey();
    await using (var content = new MemoryStream([1, 2, 3]))
    {
      await storage.PutAsync(key, content, 3, Ct);
    }
    using var http = new HttpClient();

    var internalUrl = await storage.PresignAsync(key, StorageAccess.Read, ValidFor, new PresignOptions(DownloadName: "report ü.txt"));
    var publicUrl = await storage.PresignAsync(key, StorageAccess.Read, ValidFor, new PresignOptions(StorageAudience.Public));
    using var response = await http.GetAsync(internalUrl, Ct);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal("report ü.txt", response.Content.Headers.ContentDisposition?.FileNameStar);
    Assert.Equal("storage.example", publicUrl.Host);
    Assert.Equal(9000, publicUrl.Port);
  }

  [Fact]
  public async Task Expired_presigned_url_is_refused()
  {
    using var host = infra.CreateStorageHost();
    var storage = Storage(host);
    var key = NewKey();
    await using (var content = new MemoryStream([1, 2, 3]))
    {
      await storage.PutAsync(key, content, 3, Ct);
    }
    using var http = new HttpClient();

    var url = await storage.PresignAsync(key, StorageAccess.Read, TimeSpan.FromSeconds(2));
    await Task.Delay(TimeSpan.FromSeconds(4), Ct);
    using var response = await http.GetAsync(url, Ct);

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
  }

  [Fact]
  public async Task Missing_or_deleted_object_is_reported_as_not_found()
  {
    using var host = infra.CreateStorageHost();
    var storage = Storage(host);
    var key = NewKey();
    await using (var content = new MemoryStream([1]))
    {
      await storage.PutAsync(key, content, 1, Ct);
    }

    await storage.DeleteAsync(key, Ct);

    var error = await Assert.ThrowsAsync<ObjectNotFoundException>(() => storage.OpenReadAsync(key, Ct));
    Assert.Equal(key, error.Key);
    await Assert.ThrowsAsync<ObjectNotFoundException>(() => storage.OpenReadAsync(NewKey(), Ct));
  }

  [Fact]
  public async Task Bucket_creation_is_idempotent_and_an_unreachable_storage_is_not_available()
  {
    var bucket = $"bucket-{Guid.CreateVersion7():N}"[..30];
    using var host = infra.CreateStorageHost(infra.StorageSettings(bucket));
    var storage = Storage(host);

    Assert.False(await storage.IsAvailableAsync(Ct));
    await storage.EnsureBucketAsync(Ct);
    await storage.EnsureBucketAsync(Ct);
    Assert.True(await storage.IsAvailableAsync(Ct));

    var unreachable = new Dictionary<string, string?>(infra.StorageSettings())
    {
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.Endpoint)}"] = "http://127.0.0.1:1",
    };
    using var offline = infra.CreateStorageHost(unreachable);
    Assert.False(await Storage(offline).IsAvailableAsync(Ct));
  }
}
