using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Coordinator.Resources.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.IntegrationTests.Coordinator.Resources;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ResourceEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

  private async Task<ResourceCreatedHttpResponse> CreateAsync(byte[] content, string name = "data.csv", string[]? files = null)
  {
    using var response = await Client.PostAsJsonAsync(
      "/api/resources",
      new { name, files = files ?? [name], size = content.Length, sha256 = Sha256Hex(content) },
      Ct);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<ResourceCreatedHttpResponse>(Ct))!;
  }

  private static async Task<HttpStatusCode> UploadAsync(ResourceUploadHttpResponse upload, byte[] content)
  {
    using var http = new HttpClient();
    using var request = new HttpRequestMessage(new HttpMethod(upload.Method), upload.Url) { Content = new ByteArrayContent(content) };
    foreach (var (name, value) in upload.Headers)
    {
      request.Headers.TryAddWithoutValidation(name, value);
    }
    using var response = await http.SendAsync(request, Ct);
    return response.StatusCode;
  }

  private Task<HttpResponseMessage> CompleteAsync(Guid id) => Client.PostAsync($"/api/resources/{id}/complete", content: null, Ct);

  private async Task<ResourceHttpResponse> UploadedAsync(byte[] content, string name = "data.csv", string[]? files = null)
  {
    var created = await CreateAsync(content, name, files);
    Assert.Equal(HttpStatusCode.OK, await UploadAsync(created.Upload, content));
    using var completed = await CompleteAsync(created.Resource.Id);
    Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
    return (await completed.Content.ReadFromJsonAsync<ResourceHttpResponse>(Ct))!;
  }

  private IObjectStorage Storage => Factory.Services.GetRequiredService<IObjectStorage>();

  [Fact]
  public async Task Uploaded_resource_is_ready_and_downloads_straight_from_the_storage()
  {
    var content = RandomNumberGenerator.GetBytes(2 * 1024 * 1024);
    var created = await CreateAsync(content, "raw data.csv");

    Assert.Equal((ResourceStatus.Pending, ResourceCreator.User), (created.Resource.Status, created.Resource.CreatedBy.Kind));
    Assert.Equal(HttpStatusCode.OK, await UploadAsync(created.Upload, content));
    using var completed = await CompleteAsync(created.Resource.Id);
    var ready = await completed.Content.ReadFromJsonAsync<ResourceHttpResponse>(Ct);
    Assert.Equal((ResourceStatus.Ready, content.Length, Sha256Hex(content)), (ready!.Status, ready.Size ?? 0, ready.Sha256));

    using var noRedirect = Factory.CreateClient(new() { AllowAutoRedirect = false });
    using var download = await noRedirect.GetAsync($"/api/resources/{ready.Id}/content", Ct);
    Assert.Equal(HttpStatusCode.Redirect, download.StatusCode);
    var location = Assert.Single(download.Headers.GetValues("Location"));
    Assert.DoesNotContain(location, character => character is ' ' or '"');
    using var http = new HttpClient();
    using var stored = await http.GetAsync(download.Headers.Location, Ct);
    Assert.Equal(content, await stored.Content.ReadAsByteArrayAsync(Ct));
    Assert.Equal("raw data.csv.tar", stored.Content.Headers.ContentDisposition?.FileNameStar);

    using var again = await CompleteAsync(ready.Id);
    Assert.Equal(HttpStatusCode.OK, again.StatusCode);
  }

  [Fact]
  public async Task Storage_refuses_other_bytes_and_complete_waits_for_the_upload()
  {
    var content = RandomNumberGenerator.GetBytes(1000);
    var created = await CreateAsync(content);

    Assert.Equal(HttpStatusCode.BadRequest, await UploadAsync(created.Upload, RandomNumberGenerator.GetBytes(1000)));
    using var early = await CompleteAsync(created.Resource.Id);

    Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
    using var renewed = await Client.PostAsync($"/api/resources/{created.Resource.Id}/upload", content: null, Ct);
    var upload = await renewed.Content.ReadFromJsonAsync<ResourceUploadHttpResponse>(Ct);
    Assert.Equal(HttpStatusCode.OK, await UploadAsync(upload!, content));
    using var completed = await CompleteAsync(created.Resource.Id);
    Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
  }

  [Fact]
  public async Task Content_that_does_not_match_fails_the_resource_and_is_removed()
  {
    var content = RandomNumberGenerator.GetBytes(1000);
    var created = await CreateAsync(content);
    var key = $"resources/{created.Resource.Id}";
    await using (var other = new MemoryStream(RandomNumberGenerator.GetBytes(999)))
    {
      await Storage.PutAsync(key, other, 999, Ct);
    }

    using var completed = await CompleteAsync(created.Resource.Id);

    Assert.Equal(HttpStatusCode.UnprocessableEntity, completed.StatusCode);
    Assert.Null(await Storage.GetInfoAsync(key, Ct));
    var failed = await Client.GetFromJsonAsync<ResourceHttpResponse>($"/api/resources/{created.Resource.Id}", Ct);
    Assert.Equal(ResourceStatus.Failed, failed!.Status);
    using var renew = await Client.PostAsync($"/api/resources/{created.Resource.Id}/upload", content: null, Ct);
    Assert.Equal(HttpStatusCode.Conflict, renew.StatusCode);
  }

  [Fact]
  public async Task Invalid_requests_report_every_field()
  {
    using var response = await Client.PostAsJsonAsync(
      "/api/resources",
      new { name = "a/b", files = new List<string> { "x", "x/y" }, size = -1, sha256 = "XYZ", ttlDays = 400 },
      Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.Equal(["Files", "Name", "Sha256", "Size", "TtlDays"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
    using var list = await Client.GetAsync("/api/resources?createdBy=robot", Ct);
    Assert.Equal(HttpStatusCode.BadRequest, list.StatusCode);
  }

  [Fact]
  public async Task Missing_or_pending_resources_have_no_content()
  {
    var created = await CreateAsync([1, 2, 3]);

    using var pending = await Client.GetAsync($"/api/resources/{created.Resource.Id}/content", Ct);
    using var missing = await Client.GetAsync($"/api/resources/{Guid.CreateVersion7()}", Ct);
    using var missingContent = await Client.GetAsync($"/api/resources/{Guid.CreateVersion7()}/content", Ct);

    Assert.Equal(HttpStatusCode.Conflict, pending.StatusCode);
    Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    Assert.Equal(HttpStatusCode.NotFound, missingContent.StatusCode);
  }

  [Fact]
  public async Task Job_output_cannot_be_uploaded_through_the_api_and_lists_by_its_job()
  {
    var jobId = Guid.CreateVersion7();
    var resourceId = Guid.CreateVersion7();
    await using (var scope = Factory.Services.CreateAsyncScope())
    {
      var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
      var now = TimeProvider.System.GetUtcNow();
      db.Resources.Add(new Resource
      {
        Id = resourceId,
        Name = "dist",
        Status = ResourceStatus.Pending,
        CreatedByKind = ResourceCreator.Job,
        CreatedByJobId = jobId,
        CreatedByAttempt = 1,
        OutputName = "dist",
        CreatedAt = now,
        ExpiresAt = now.AddDays(7),
      });
      await db.SaveChangesAsync(Ct);
    }

    using var renew = await Client.PostAsync($"/api/resources/{resourceId}/upload", content: null, Ct);
    using var complete = await CompleteAsync(resourceId);
    var page = await Client.GetFromJsonAsync<ResourcePageHttpResponse>($"/api/resources?createdBy=job&jobId={jobId}", Ct);

    Assert.Equal(HttpStatusCode.Conflict, renew.StatusCode);
    Assert.Equal(HttpStatusCode.Conflict, complete.StatusCode);
    var listed = Assert.Single(page!.Items);
    Assert.Equal(new ResourceCreatorHttpResponse(ResourceCreator.Job, jobId, 1, "dist"), listed.CreatedBy);
  }

  [Fact]
  public async Task List_finds_by_a_name_fragment_and_status()
  {
    var marker = Guid.CreateVersion7().ToString("N")[..12];
    var ready = await UploadedAsync([1, 2], $"model_{marker}%v1.bin");
    var pending = (await CreateAsync([3], $"MODEL_{marker}%v2.bin")).Resource;
    await UploadedAsync([4], $"other_{marker}.bin");

    var page = await Client.GetFromJsonAsync<ResourcePageHttpResponse>($"/api/resources?q={Uri.EscapeDataString($"model_{marker}%")}", Ct);
    Assert.Equal([pending.Id, ready.Id], page!.Items.Select(item => item.Id));

    var readyOnly = await Client.GetFromJsonAsync<ResourcePageHttpResponse>($"/api/resources?q=model_{marker}&status=ready", Ct);
    Assert.Equal([ready.Id], readyOnly!.Items.Select(item => item.Id));

    using var bad = await Client.GetAsync($"/api/resources?status=done&q={new string('x', ResourceLimits.NameMaxLength + 1)}", Ct);
    Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    var problem = await bad.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.Equal(["q", "status"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task List_pages_newest_first_and_delete_removes_the_row_and_the_object()
  {
    var first = await UploadedAsync([1]);
    var second = await UploadedAsync([2]);
    var third = await UploadedAsync([3]);

    var page = await Client.GetFromJsonAsync<ResourcePageHttpResponse>("/api/resources?createdBy=user&limit=2", Ct);
    var next = await Client.GetFromJsonAsync<ResourcePageHttpResponse>($"/api/resources?createdBy=user&limit=2&after={page!.NextAfter}", Ct);

    Assert.Equal([third.Id, second.Id], page.Items.Select(r => r.Id));
    Assert.Contains(first.Id, next!.Items.Select(r => r.Id));
    using var deleted = await Client.DeleteAsync($"/api/resources/{second.Id}", Ct);
    using var gone = await Client.DeleteAsync($"/api/resources/{second.Id}", Ct);
    Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    Assert.Null(await Storage.GetInfoAsync($"resources/{second.Id}", Ct));
    await using var scope = Factory.Services.CreateAsyncScope();
    Assert.False(await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Resources.AnyAsync(r => r.Id == second.Id, Ct));
  }
}
