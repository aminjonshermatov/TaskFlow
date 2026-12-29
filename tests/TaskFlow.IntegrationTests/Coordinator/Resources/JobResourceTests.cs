using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;

using MassTransit;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Coordinator.Resources.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Resources;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobResourceTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private const string WorkerId = "resource-worker";

  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

  private async Task<Guid> ReadyResourceAsync(byte[] content, string name = "data.csv", string[]? files = null)
  {
    using var created = await Client.PostAsJsonAsync("/api/resources", new { name, files = files ?? [name], size = content.Length, sha256 = Sha256Hex(content) }, Ct);
    var body = (await created.Content.ReadFromJsonAsync<ResourceCreatedHttpResponse>(Ct))!;
    using var http = new HttpClient();
    using var put = new HttpRequestMessage(HttpMethod.Put, body.Upload.Url) { Content = new ByteArrayContent(content) };
    foreach (var (header, value) in body.Upload.Headers)
    {
      put.Headers.TryAddWithoutValidation(header, value);
    }
    using var uploaded = await http.SendAsync(put, Ct);
    uploaded.EnsureSuccessStatusCode();
    using var completed = await Client.PostAsync($"/api/resources/{body.Resource.Id}/complete", content: null, Ct);
    completed.EnsureSuccessStatusCode();
    return body.Resource.Id;
  }

  private async Task<Guid> SeedQueuedJobAsync(Guid inputId, string outputName = "report")
  {
    var now = TimeProvider.System.GetUtcNow();
    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(),
      CurrentState = JobStatus.Queued,
      Command = "make",
      TimeoutSeconds = 60,
      MaxAttempts = 1,
      AttemptLimit = 1,
      CurrentAttempt = 1,
      StartAt = now,
      CreatedAt = now,
      UpdatedAt = now,
      Outputs = [new JobOutput { Name = outputName, Path = "out/report.txt" }],
    };
    job.Attempts.Add(new JobAttempt { JobId = job.CorrelationId, Attempt = 1 });
    job.Inputs.Add(new JobInput { JobId = job.CorrelationId, ResourceId = inputId, Path = "inputs" });
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.Add(job);
    await db.SaveChangesAsync(Ct);
    return job.CorrelationId;
  }

  private async Task<Resource> WaitForOutputAsync(Guid jobId, string status)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(30));
    while (true)
    {
      await using (var scope = Factory.Services.CreateAsyncScope())
      {
        var output = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Resources
          .AsNoTracking()
          .SingleOrDefaultAsync(r => r.CreatedByJobId == jobId, timeout.Token);
        if (output?.Status == status)
        {
          return output;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }
  }

  [Fact]
  public async Task Started_attempt_reads_its_input_and_writes_an_output_that_becomes_a_ready_job_resource()
  {
    var input = RandomNumberGenerator.GetBytes(4096);
    var inputId = await ReadyResourceAsync(input);
    var jobId = await SeedQueuedJobAsync(inputId);
    var bus = Factory.Services.GetRequiredService<IBus>();

    var decision = (await bus.CreateRequestClient<AttemptStarting>()
      .GetResponse<AttemptStartDecision>(new AttemptStarting(jobId, 1, WorkerId), Ct)).Message;
    var again = (await bus.CreateRequestClient<AttemptStarting>()
      .GetResponse<AttemptStartDecision>(new AttemptStarting(jobId, 1, WorkerId), Ct)).Message;

    Assert.Equal(AttemptStartVerdict.Start, decision.Verdict);
    var download = Assert.Single(decision.Inputs!);
    Assert.Equal((inputId, "inputs", Sha256Hex(input)), (download.ResourceId, download.Path, download.Sha256));
    Assert.Equal(["data.csv"], download.Files);
    using var http = new HttpClient();
    Assert.Equal(input, await http.GetByteArrayAsync(download.Url, Ct));
    var upload = Assert.Single(decision.Outputs!);
    Assert.Equal(upload.ResourceId, Assert.Single(again.Outputs!).ResourceId);

    var report = RandomNumberGenerator.GetBytes(1000);
    using (var put = await http.PutAsync(upload.Url, new ByteArrayContent(report), Ct))
    {
      put.EnsureSuccessStatusCode();
    }
    await bus.Publish(new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 2, null, TimeProvider.System.GetUtcNow(),
      [new UploadedOutput("report", upload.ResourceId, report.Length, Sha256Hex(report), ["report.txt"], null)]), Ct);

    var output = await WaitForOutputAsync(jobId, ResourceStatus.Ready);
    Assert.Equal((upload.ResourceId, "report", 1, report.Length, Sha256Hex(report)),
      (output.Id, output.OutputName, output.CreatedByAttempt ?? 0, output.Size ?? 0, output.Sha256));
    var job = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{jobId}", Ct);
    Assert.Equal(ResourceStatus.Ready, Assert.Single(job!.Outputs!).Resource?.Status);
    var listed = Assert.Single(job.Inputs!);
    Assert.Equal((inputId, "inputs", (string?)null), (listed.ResourceId, listed.Path, listed.ParentKey));
    Assert.Equal(("data.csv", ResourceStatus.Ready), (listed.Resource?.Name, listed.Resource?.Status));
  }

  [Fact]
  public async Task Output_that_is_not_in_the_storage_fails()
  {
    var jobId = await SeedQueuedJobAsync(await ReadyResourceAsync([1, 2, 3]));
    var bus = Factory.Services.GetRequiredService<IBus>();
    var decision = (await bus.CreateRequestClient<AttemptStarting>()
      .GetResponse<AttemptStartDecision>(new AttemptStarting(jobId, 1, WorkerId), Ct)).Message;
    var upload = Assert.Single(decision.Outputs!);

    await bus.Publish(new JobFinished(jobId, 1, WorkerId, JobResult.Succeeded, 0, null, TimeProvider.System.GetUtcNow(),
      [new UploadedOutput("report", upload.ResourceId, 10, new string('0', 64), ["report.txt"], null)]), Ct);

    Assert.Equal(upload.ResourceId, (await WaitForOutputAsync(jobId, ResourceStatus.Failed)).Id);
  }

  [Fact]
  public async Task Submitted_job_keeps_its_inputs_and_outputs_and_needs_ready_inputs()
  {
    var inputId = await ReadyResourceAsync([7, 7, 7], "model.bin");
    using var pending = await Client.PostAsJsonAsync("/api/resources", new { name = "later.csv", files = new List<string> { "later.csv" }, size = 1, sha256 = new string('1', 64) }, Ct);
    var pendingId = (await pending.Content.ReadFromJsonAsync<ResourceCreatedHttpResponse>(Ct))!.Resource.Id;

    using var created = await Client.PostAsJsonAsync("/api/jobs", new
    {
      command = "make",
      timeoutSeconds = 60,
      inputs = new[] { new { resourceId = inputId } },
      outputs = new[] { new { name = "dist", path = "dist" } },
    }, Ct);
    using var notReady = await Client.PostAsJsonAsync("/api/jobs", new
    {
      command = "make",
      timeoutSeconds = 60,
      inputs = new[] { new { resourceId = pendingId } },
    }, Ct);
    using var invalid = await Client.PostAsJsonAsync("/api/jobs", new
    {
      command = "make",
      timeoutSeconds = 60,
      inputs = new[] { new { resourceId = inputId, path = "../etc" }, new { resourceId = inputId, path = "a" } },
      outputs = new[] { new { name = "Dist", path = "dist" }, new { name = "x", path = "a/c" }, new { name = "y", path = "out/dist" } },
    }, Ct);
    using var conflicting = await Client.PostAsJsonAsync("/api/jobs", new
    {
      command = "make",
      timeoutSeconds = 60,
      inputs = new[] { new { resourceId = inputId }, new { resourceId = await ReadyResourceAsync([8], "other.bin", ["model.bin"]) } },
    }, Ct);
    using var nested = await Client.PostAsJsonAsync("/api/jobs", new
    {
      command = "make",
      timeoutSeconds = 60,
      inputs = new object[] { new { resourceId = inputId }, new { resourceId = await ReadyResourceAsync([9], "conf", ["conf/app.yaml"]), path = "inputs/model.bin" } },
    }, Ct);

    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var jobId = (await created.Content.ReadFromJsonAsync<JobHttpResponse>(Ct))!.Id;
    var job = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{jobId}", Ct);
    Assert.Equal("inputs", Assert.Single(job!.Inputs!).Path);
    Assert.Equal(new JobOutputHttpResponse("dist", "dist", null), Assert.Single(job.Outputs!));
    Assert.Equal(HttpStatusCode.UnprocessableEntity, notReady.StatusCode);
    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    var problem = await invalid.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.Equal(["Inputs[0].Path", "Outputs[0].Name", "Outputs[1].Path", "Outputs[2].Path"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
    Assert.Equal(HttpStatusCode.UnprocessableEntity, conflicting.StatusCode);
    Assert.Contains("inputs/model.bin", (await conflicting.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Detail);
    Assert.Equal(HttpStatusCode.UnprocessableEntity, nested.StatusCode);
  }

  [Fact]
  public async Task Input_of_a_job_that_has_not_started_is_neither_deleted_nor_cleaned_up()
  {
    var inputId = await ReadyResourceAsync([9]);
    await SeedQueuedJobAsync(inputId);
    await using (var scope = Factory.Services.CreateAsyncScope())
    {
      await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Resources
        .Where(r => r.Id == inputId)
        .ExecuteUpdateAsync(set => set.SetProperty(r => r.ExpiresAt, TimeProvider.System.GetUtcNow().AddDays(-1)), Ct);
    }

    using var deleted = await Client.DeleteAsync($"/api/resources/{inputId}", Ct);
    await Factory.Services.GetRequiredService<ResourceCleanup>().CleanupOnceAsync(Ct);

    Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
    using var still = await Client.GetAsync($"/api/resources/{inputId}", Ct);
    Assert.Equal(HttpStatusCode.OK, still.StatusCode);
  }
}
