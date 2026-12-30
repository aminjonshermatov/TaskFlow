using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

public sealed class CoordinatorFixture(InfraFixture infra) : IAsyncLifetime
{
  public CoordinatorFactory Factory { get; private set; } = null!;
  public HttpClient Client { get; private set; } = null!;

  public async ValueTask InitializeAsync()
  {
    Factory = await CoordinatorFactory.CreateAsync(infra, TestContext.Current.CancellationToken);
    Client = Factory.CreateClient();
  }

  public async ValueTask DisposeAsync()
  {
    Client.Dispose();
    await Factory.DisposeAsync();
  }
}

[Collection(InfraCollectionDefinition.Name)]
public sealed class SubmitJobEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private const string ValidBody = """{"command":"echo hi","timeoutSeconds":10}""";

  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private Task<HttpResponseMessage> PostAsync(string body, string? idempotencyKey = null)
  {
    var request = new HttpRequestMessage(HttpMethod.Post, "/api/jobs")
    {
      Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };
    if (idempotencyKey is not null)
    {
      request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
    }
    return Client.SendAsync(request, Ct);
  }

  private static async Task<JobHttpResponse> ReadJobAsync(HttpResponseMessage response)
  {
    var job = await response.Content.ReadFromJsonAsync<JobHttpResponse>(Ct);
    Assert.NotNull(job);
    return job;
  }

  private static async Task<ValidationProblemDetails> ReadValidationProblemAsync(HttpResponseMessage response)
  {
    Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.NotNull(problem);
    return problem;
  }

  [Fact]
  public async Task Job_params_are_stored_returned_and_part_of_the_idempotency_fingerprint()
  {
    var key = Guid.NewGuid().ToString();
    using var first = new HttpRequestMessage(HttpMethod.Post, "/api/jobs")
    {
      Content = JsonContent.Create(new { command = "echo \"$TASKFLOW_PARAM_env\"", timeoutSeconds = 10, @params = new Dictionary<string, string> { ["env"] = "prod" } }),
    };
    first.Headers.Add(IdempotencyHeaders.Key, key);
    using var created = await Client.SendAsync(first, TestContext.Current.CancellationToken);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var job = (await created.Content.ReadFromJsonAsync<JobHttpResponse>(TestContext.Current.CancellationToken))!;

    var details = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{job.Id}", TestContext.Current.CancellationToken);
    Assert.Equal(new Dictionary<string, string> { ["env"] = "prod" }, details!.Params);

    using var other = new HttpRequestMessage(HttpMethod.Post, "/api/jobs")
    {
      Content = JsonContent.Create(new { command = "echo \"$TASKFLOW_PARAM_env\"", timeoutSeconds = 10, @params = new Dictionary<string, string> { ["env"] = "staging" } }),
    };
    other.Headers.Add(IdempotencyHeaders.Key, key);
    using var mismatch = await Client.SendAsync(other, TestContext.Current.CancellationToken);
    Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);

    using var invalid = await Client.PostAsJsonAsync("/api/jobs",
      new { command = "true", timeoutSeconds = 10, @params = new Dictionary<string, string> { ["Bad-Name"] = "x", ["ok"] = new string('v', 1001) } },
      TestContext.Current.CancellationToken);
    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    var problem = await invalid.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestContext.Current.CancellationToken);
    Assert.Equal(["Params.Bad-Name", "Params.ok"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task Metrics_count_created_jobs_and_key_replays_by_result()
  {
    var meters = Factory.Services.GetRequiredService<IMeterFactory>();
    using var submitted = new MetricCollector<long>(meters, OtelConstants.TaskFlow, JobMetrics.SubmittedName);
    using var replays = new MetricCollector<long>(meters, OtelConstants.TaskFlow, JobMetrics.IdempotentReplaysName);
    var key = Guid.CreateVersion7().ToString();

    using var created = await PostAsync(ValidBody, key);
    using var replayed = await PostAsync(ValidBody, key);
    using var mismatch = await PostAsync("""{"command":"echo other","timeoutSeconds":10}""", key);

    Assert.Equal(
      (HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity),
      (created.StatusCode, replayed.StatusCode, mismatch.StatusCode));
    Assert.Equal(1, submitted.GetMeasurementSnapshot().Sum(m => m.Value));
    var byResult = replays.GetMeasurementSnapshot()
      .GroupBy(m => (string?)m.Tags[JobMetrics.ResultTag] ?? "")
      .ToDictionary(g => g.Key, g => g.Sum(m => m.Value));
    Assert.Equal(1, byResult[JobMetrics.Replayed]);
    Assert.Equal(1, byResult[JobMetrics.Mismatch]);
  }

  private async Task<int> CountJobsAsync(string? idempotencyKey = null)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    var jobs = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs;
    return idempotencyKey is null
      ? await jobs.CountAsync(Ct)
      : await jobs.CountAsync(job => job.IdempotencyKey == idempotencyKey, Ct);
  }

  [Fact]
  public async Task ConcurrentPostsWithSameKey_CreateExactlyOneJob()
  {
    const int Requests = 10;
    var key = Guid.CreateVersion7().ToString();

    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var calls = Enumerable.Range(0, Requests)
      .Select(_ => Task.Run(async () =>
      {
        await start.Task;
        return await PostAsync(ValidBody, key);
      }, Ct))
      .ToList();
    start.SetResult();
    var responses = await Task.WhenAll(calls);

    try
    {
      var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
      Assert.False(created.Headers.Contains(IdempotencyHeaders.Replayed));

      var replayed = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
      Assert.Equal(Requests - 1, replayed.Count);
      Assert.All(replayed, r => Assert.Equal(["true"], r.Headers.GetValues(IdempotencyHeaders.Replayed)));

      var ids = new HashSet<Guid>();
      foreach (var response in responses)
      {
        ids.Add((await ReadJobAsync(response)).Id);
      }
      Assert.Single(ids);
      Assert.Equal(1, await CountJobsAsync(key));
    }
    finally
    {
      foreach (var response in responses)
      {
        response.Dispose();
      }
    }
  }

  [Fact]
  public async Task SameKeyDifferentBody_Is422AndKeepsOneJob()
  {
    var key = Guid.CreateVersion7().ToString();

    using var first = await PostAsync(ValidBody, key);
    using var second = await PostAsync("""{"command":"echo bye","timeoutSeconds":10}""", key);

    Assert.Equal(HttpStatusCode.Created, first.StatusCode);
    Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
    Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    Assert.Equal(1, await CountJobsAsync(key));
  }

  [Fact]
  public async Task WithoutKey_SameBodyTwice_CreatesTwoJobs()
  {
    var before = await CountJobsAsync();

    using var first = await PostAsync(ValidBody);
    using var second = await PostAsync(ValidBody);

    Assert.Equal(HttpStatusCode.Created, first.StatusCode);
    Assert.Equal(HttpStatusCode.Created, second.StatusCode);
    Assert.NotEqual((await ReadJobAsync(first)).Id, (await ReadJobAsync(second)).Id);
    Assert.Equal(before + 2, await CountJobsAsync());
  }

  [Fact]
  public async Task InvalidBodyWithKey_Is400_ThenFixedBodyWithSameKey_Is201()
  {
    var key = Guid.CreateVersion7().ToString();

    using var invalid = await PostAsync(
      """{"command":"echo hi","timeoutSeconds":0,"retry":{"retryOn":["nope"]}}""", key);

    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    var problem = await ReadValidationProblemAsync(invalid);
    Assert.Contains("TimeoutSeconds", problem.Errors.Keys);
    Assert.Contains("Retry.RetryOn", problem.Errors.Keys);
    Assert.Equal(0, await CountJobsAsync(key));

    using var fixedResponse = await PostAsync(ValidBody, key);

    Assert.Equal(HttpStatusCode.Created, fixedResponse.StatusCode);
    Assert.Equal(1, await CountJobsAsync(key));
  }

  [Fact]
  public async Task Created_LocationPointsToTheJob()
  {
    using var created = await PostAsync(
      """{"command":"echo hi","timeoutSeconds":10,"retry":{"maxAttempts":3,"retryOn":["failed","lost"],"backoffSeconds":5}}""");

    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var job = await ReadJobAsync(created);
    Assert.NotNull(created.Headers.Location);
    Assert.Equal($"/api/jobs/{job.Id}", created.Headers.Location.AbsolutePath);
    Assert.Equal(3, job.Retry.MaxAttempts);
    Assert.Equal(["lost", "failed"], job.Retry.RetryOn);
    Assert.Equal(5, job.Retry.BackoffSeconds);
    Assert.Equal(job.CreatedAt, job.StartAt);

    using var fetched = await Client.GetAsync(created.Headers.Location, Ct);

    Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
    Assert.Equal(job.Id, (await ReadJobAsync(fetched)).Id);
  }

  [Fact]
  public async Task Replay_ReturnsCurrentStateNotTheOriginalResponse()
  {
    var key = Guid.CreateVersion7().ToString();

    using var created = await PostAsync(ValidBody, key);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var original = await ReadJobAsync(created);
    Assert.Equal("scheduled", original.Status);

    await using (var scope = Factory.Services.CreateAsyncScope())
    {
      await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
        .Where(job => job.CorrelationId == original.Id)
        .ExecuteUpdateAsync(setters => setters
          .SetProperty(job => job.CurrentState, "running"), Ct);
    }

    using var replayed = await PostAsync(ValidBody, key);

    Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
    var replay = await ReadJobAsync(replayed);
    Assert.Equal(original.Id, replay.Id);
    Assert.Equal("running", replay.Status);
  }

  [Fact]
  public async Task Created_TimestampsMatchSubsequentGet()
  {
    using var created = await PostAsync("""{"command":"echo hi","timeoutSeconds":10}""");
    var job = await ReadJobAsync(created);

    using var fetched = await Client.GetAsync(created.Headers.Location, Ct);
    var stored = await ReadJobAsync(fetched);

    Assert.Equal(stored.CreatedAt, job.CreatedAt);
    Assert.Equal(stored.StartAt, job.StartAt);
  }

  [Fact]
  public async Task RepeatedKeyHeader_Is400()
  {
    var request = new HttpRequestMessage(HttpMethod.Post, "/api/jobs")
    {
      Content = new StringContent(ValidBody, Encoding.UTF8, "application/json"),
    };
    request.Headers.Add(IdempotencyHeaders.Key, ["key-a", "key-b"]);

    using var response = await Client.SendAsync(request, Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await ReadValidationProblemAsync(response);
    Assert.Contains(IdempotencyHeaders.Key, problem.Errors.Keys);
    Assert.Equal(0, await CountJobsAsync("key-a,key-b"));
  }

  [Fact]
  public async Task EmptyKey_Is400()
  {
    var context = await Factory.Server.SendAsync(c =>
    {
      c.Request.Method = HttpMethods.Post;
      c.Request.Path = "/api/jobs";
      c.Request.ContentType = "application/json";
      c.Request.Headers[IdempotencyHeaders.Key] = "";
      c.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(ValidBody));
    }, Ct);

    Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
  }

  [Theory]
  [InlineData(" ")]
  [InlineData("a b")]
  [InlineData("ключ")]
  public async Task MalformedKey_Is400(string key)
  {
    var request = new HttpRequestMessage(HttpMethod.Post, "/api/jobs")
    {
      Content = new StringContent(ValidBody, Encoding.UTF8, "application/json"),
    };
    Assert.True(request.Headers.TryAddWithoutValidation(IdempotencyHeaders.Key, key));

    using var response = await Client.SendAsync(request, Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await ReadValidationProblemAsync(response);
    Assert.Contains(IdempotencyHeaders.Key, problem.Errors.Keys);
  }

  [Fact]
  public async Task TooLongKey_Is400()
  {
    using var response = await PostAsync(ValidBody, new string('k', 129));

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await ReadValidationProblemAsync(response);
    Assert.Contains(IdempotencyHeaders.Key, problem.Errors.Keys);
  }

  [Theory]
  [InlineData("""{"command":"echo hi","timeoutSeconds":86401}""", "TimeoutSeconds")]
  [InlineData("""{"command":"echo hi","timeoutSeconds":10,"retry":{"maxAttempts":11}}""", "Retry.MaxAttempts")]
  [InlineData("""{"command":"echo hi","timeoutSeconds":10,"retry":{"backoffSeconds":3601}}""", "Retry.BackoffSeconds")]
  public async Task ValueAboveLimit_Is400WithFieldKey(string body, string expectedKey)
  {
    var key = Guid.CreateVersion7().ToString();

    using var response = await PostAsync(body, key);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await ReadValidationProblemAsync(response);
    Assert.Equal(expectedKey, Assert.Single(problem.Errors).Key);
    Assert.Equal(0, await CountJobsAsync(key));
  }

  [Fact]
  public async Task MalformedJson_Is400ProblemDetails()
  {
    using var response = await PostAsync("""{"command": """);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
  }

  [Fact]
  public async Task NumberSentAsString_Is400()
  {
    var key = Guid.CreateVersion7().ToString();

    using var response = await PostAsync("""{"command":"echo hi","timeoutSeconds":"10"}""", key);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    Assert.Equal(0, await CountJobsAsync(key));
  }

  [Fact]
  public async Task Metadata_IsStoredAndReturned_ReplayMatchesOnlyTheSameMetadata()
  {
    var key = Guid.CreateVersion7().ToString();
    const string Body = """
      {"command":"echo hi","timeoutSeconds":10,"name":"Nightly backup","description":"line 1\nline 2","tags":["nightly","backup"]}
      """;

    using var created = await PostAsync(Body, key);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var job = await ReadJobAsync(created);
    Assert.Equal("Nightly backup", job.Name);
    Assert.Null(job.Description);
    Assert.Equal(["nightly", "backup"], job.Tags);

    var fetched = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{job.Id}", Ct);
    Assert.NotNull(fetched);
    Assert.Equal(job.Name, fetched.Name);
    Assert.Equal("line 1\nline 2", fetched.Description);
    Assert.Equal(job.Tags, fetched.Tags);

    using var reordered = await PostAsync(Body.Replace("""["nightly","backup"]""", """["backup","nightly"]""", StringComparison.Ordinal), key);
    Assert.Equal(HttpStatusCode.OK, reordered.StatusCode);

    using var otherTags = await PostAsync(Body.Replace("""["nightly","backup"]""", """["nightly"]""", StringComparison.Ordinal), key);
    Assert.Equal(HttpStatusCode.UnprocessableEntity, otherTags.StatusCode);
    Assert.Equal(1, await CountJobsAsync(key));
  }

  [Fact]
  public async Task WithoutMetadata_NameIsNullAndTagsAreEmpty()
  {
    using var created = await PostAsync(ValidBody);

    var job = await ReadJobAsync(created);
    Assert.Null(job.Name);
    Assert.Null(job.Description);
    Assert.Empty(job.Tags);
  }

  [Theory]
  [InlineData("""{"command":"echo hi","timeoutSeconds":10,"name":"  "}""", "Name")]
  [InlineData("""{"command":"echo hi","timeoutSeconds":10,"description":""}""", "Description")]
  [InlineData("""{"command":"echo hi","timeoutSeconds":10,"tags":["Backup"]}""", "Tags")]
  [InlineData("""{"command":"echo hi","timeoutSeconds":10,"tags":["a","b","c","d","e","f","g","h"]}""", "Tags")]
  public async Task InvalidMetadata_Is400WithFieldKey(string body, string expectedKey)
  {
    var key = Guid.CreateVersion7().ToString();

    using var response = await PostAsync(body, key);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await ReadValidationProblemAsync(response);
    Assert.Equal(expectedKey, Assert.Single(problem.Errors).Key);
    Assert.Equal(0, await CountJobsAsync(key));
  }
}
