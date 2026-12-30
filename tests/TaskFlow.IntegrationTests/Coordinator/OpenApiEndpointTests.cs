using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Hosting;

using TaskFlow.Contracts.Jobs;

using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;

namespace TaskFlow.IntegrationTests.Coordinator;

[Collection(InfraCollectionDefinition.Name)]
public sealed class OpenApiEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task OpenApiDocument_IsServed()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    Assert.True(document.RootElement.TryGetProperty("openapi", out _));
    var paths = document.RootElement.GetProperty("paths");
    Assert.True(paths.TryGetProperty("/api/jobs", out _));
    Assert.False(paths.TryGetProperty("/ping", out _));
  }

  [Fact]
  public async Task OpenApiDocument_DescribesTypesForClientGeneration()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var root = document.RootElement;

    var job = root.GetProperty("components").GetProperty("schemas").GetProperty("JobHttpResponse").GetProperty("properties");
    Assert.Equal("integer", job.GetProperty("timeoutSeconds").GetProperty("type").GetString());
    Assert.Equal("integer", job.GetProperty("currentAttempt").GetProperty("type").GetString());
    Assert.Contains("timed_out", EnumValues(job.GetProperty("status")));

    var list = root.GetProperty("paths").GetProperty("/api/jobs").GetProperty("get");
    var parameters = list.GetProperty("parameters").EnumerateArray()
      .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("schema"));
    Assert.Equal("integer", parameters["limit"].GetProperty("type").GetString());
    Assert.Equal("array", parameters["status"].GetProperty("type").GetString());
    Assert.Contains("timed_out", EnumValues(parameters["status"].GetProperty("items")));
    Assert.Equal("array", parameters["tag"].GetProperty("type").GetString());
    Assert.Equal("date-time", parameters["createdFrom"].GetProperty("format").GetString());
    Assert.True(list.GetProperty("responses").TryGetProperty("503", out _));

    var tags = root.GetProperty("paths").GetProperty("/api/jobs/tags").GetProperty("get");
    Assert.Contains(tags.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "q");
    var request = root.GetProperty("components").GetProperty("schemas").GetProperty("SubmitJobHttpRequest").GetProperty("properties");
    Assert.Equal(7, request.GetProperty("tags").GetProperty("maxItems").GetInt32());
  }

  [Fact]
  public async Task OpenApiDocument_DescribesLogHistoryResponses()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));

    var logs = document.RootElement.GetProperty("paths").GetProperty("/api/jobs/{jobId}/logs").GetProperty("get");
    var responses = logs.GetProperty("responses");
    foreach (var code in new[] { "200", "400", "404", "503" })
    {
      Assert.True(responses.TryGetProperty(code, out _), $"Response {code} is not described.");
    }
    var parameters = logs.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString()).ToList();
    Assert.Equal(["jobId", "beforeAttempt", "beforeSeq", "limit"], parameters);
  }

  [Fact]
  public async Task OpenApiDocument_DescribesLogStreamEvents()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var root = document.RootElement;

    var responses = root.GetProperty("paths").GetProperty("/api/jobs/{jobId}/logs/stream").GetProperty("get").GetProperty("responses");
    var events = responses.GetProperty("200").GetProperty("content").GetProperty("text/event-stream").GetProperty("schema").GetProperty("oneOf");
    Assert.Equal(
      ["#/components/schemas/JobLogEventHttpResponse", "#/components/schemas/JobLogEndHttpResponse", "#/components/schemas/SsePingHttpResponse"],
      events.EnumerateArray().Select(e => e.GetProperty("$ref").GetString()));
    Assert.True(responses.GetProperty("404").GetProperty("content").TryGetProperty("application/problem+json", out _));
    Assert.Equal(
      [("log", "JobLogEventHttpResponse"), ("end", "JobLogEndHttpResponse"), ("ping", "SsePingHttpResponse")],
      SseEventNames(responses.GetProperty("200")));

    var log = root.GetProperty("components").GetProperty("schemas").GetProperty("JobLogEventHttpResponse").GetProperty("properties");
    Assert.Equal(["attempt", "firstSeq", "lines"], log.EnumerateObject().Select(p => p.Name));
  }

  [Fact]
  public async Task OpenApiDocument_DescribesEventStream()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var root = document.RootElement;

    var get = root.GetProperty("paths").GetProperty("/api/events/stream").GetProperty("get");
    Assert.Equal("Events", Assert.Single(get.GetProperty("tags").EnumerateArray()).GetString());
    var events = get.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("text/event-stream").GetProperty("schema").GetProperty("oneOf");
    Assert.Equal(
      ["#/components/schemas/JobUpdatedHttpResponse", "#/components/schemas/RunUpdatedHttpResponse", "#/components/schemas/SsePingHttpResponse"],
      events.EnumerateArray().Select(e => e.GetProperty("$ref").GetString()));

    Assert.Equal(
      [("job-updated", "JobUpdatedHttpResponse"), ("run-updated", "RunUpdatedHttpResponse"), ("ping", "SsePingHttpResponse")],
      SseEventNames(get.GetProperty("responses").GetProperty("200")));

    var update = root.GetProperty("components").GetProperty("schemas").GetProperty("JobUpdatedHttpResponse").GetProperty("properties");
    Assert.Equal(["jobId", "status", "attempt", "runId", "reopens"], update.EnumerateObject().Select(p => p.Name));
    var runUpdate = root.GetProperty("components").GetProperty("schemas").GetProperty("RunUpdatedHttpResponse").GetProperty("properties");
    Assert.Equal(["runId", "status"], runUpdate.EnumerateObject().Select(p => p.Name));
  }

  [Fact]
  public async Task OpenApiDocument_DescribesCancelResponses()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));

    var cancel = document.RootElement.GetProperty("paths").GetProperty("/api/jobs/{jobId}/cancel").GetProperty("post");
    var responses = cancel.GetProperty("responses");
    foreach (var code in new[] { "202", "404", "409", "503" })
    {
      Assert.True(responses.TryGetProperty(code, out _), $"Response {code} is not described.");
    }
    foreach (var code in new[] { "404", "409" })
    {
      Assert.True(responses.GetProperty(code).GetProperty("content").TryGetProperty("application/problem+json", out _),
        $"Response {code} is not described as ProblemDetails.");
    }
  }

  [Fact]
  public async Task OpenApiDocument_DescribesSubmitLimits()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

    var submit = schemas.GetProperty("SubmitJobHttpRequest").GetProperty("properties");
    AssertRange(submit.GetProperty("timeoutSeconds"), JobLimits.TimeoutSecondsMin, JobLimits.TimeoutSecondsMax);

    var retry = schemas.GetProperty("RetryHttpRequest").GetProperty("properties");
    AssertRange(retry.GetProperty("maxAttempts"), JobLimits.MaxAttemptsMin, JobLimits.MaxAttemptsMax);
    AssertRange(retry.GetProperty("backoffSeconds"), JobLimits.BackoffSecondsMin, JobLimits.BackoffSecondsMax);
  }

  [Fact]
  public async Task OpenApiDocument_DescribesStringCodesAsEnums()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
    JsonElement Property(string schema, string property) => schemas.GetProperty(schema).GetProperty("properties").GetProperty(property);

    Assert.Equal(["canceled", "failed", "lost", "out_of_memory", "succeeded", "timed_out", null], EnumValues(Property("JobAttemptHttpResponse", "result")));
    Assert.Contains("queued", EnumValues(Property("JobUpdatedHttpResponse", "status")));
    Assert.Equal(["canceled", "failed", "lost", "out_of_memory", "succeeded", "timed_out", "upstream_failed"], EnumValues(Property("JobLogEndHttpResponse", "status")));
    Assert.Equal(["blocked", "upstream_failed"], EnumValues(Property("JobHttpResponse", "status")).Where(s => s is "blocked" or "upstream_failed"));
    Assert.Equal(["completed", "timeout"], EnumValues(Property("JobLogEndHttpResponse", "reason")));
    Assert.Equal(["stderr", "stdout"], EnumValues(Property("JobLogLineHttpResponse", "stream")));
    Assert.Equal(["failed", "lost", "timed_out"], EnumValues(Property("RetryHttpRequest", "retryOn").GetProperty("items")));
    Assert.Equal(["failed", "lost", "timed_out"], EnumValues(Property("RetryHttpResponse", "retryOn").GetProperty("items")));
  }

  [Fact]
  public async Task OpenApiDocument_MarksOptionalFields()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
    List<string?> Required(string schema) =>
      schemas.GetProperty(schema).TryGetProperty("required", out var required)
        ? [.. required.EnumerateArray().Select(name => name.GetString())]
        : [];

    Assert.DoesNotContain("attempts", Required("JobHttpResponse"));
    Assert.Contains("dueAt", Required("JobHttpResponse"));
    Assert.Equal(["command", "timeoutSeconds"], Required("SubmitJobHttpRequest"));
    Assert.Empty(Required("RetryHttpRequest"));
  }

  [Fact]
  public async Task OpenApiDocument_DescribesSubmitAndGetProblems()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var paths = document.RootElement.GetProperty("paths");

    var submit = paths.GetProperty("/api/jobs").GetProperty("post").GetProperty("responses");
    var get = paths.GetProperty("/api/jobs/{jobId}").GetProperty("get").GetProperty("responses");
    Assert.True(submit.GetProperty("422").GetProperty("content").TryGetProperty("application/problem+json", out _));
    Assert.True(get.GetProperty("404").GetProperty("content").TryGetProperty("application/problem+json", out _));
  }

  [Fact]
  public async Task OpenApiDocument_IsSortedForStableDiffs()
  {
    using var response = await coordinator.Client.GetAsync("/openapi/v1.json", Ct);
    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    var root = document.RootElement;

    var paths = root.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
    var schemas = root.GetProperty("components").GetProperty("schemas").EnumerateObject().Select(p => p.Name).ToList();
    Assert.Equal(paths.Order(StringComparer.Ordinal), paths);
    Assert.Equal(schemas.Order(StringComparer.Ordinal), schemas);
    Assert.DoesNotContain(schemas, name => name.StartsWith("SseItemOf", StringComparison.Ordinal));
  }

  [Fact]
  public async Task BuildTimeDocument_MatchesTheServedOne()
  {
    var served = JsonNode.Parse(await coordinator.Client.GetStringAsync("/openapi/v1.json", Ct))!.AsObject();
    var buildTime = JsonNode.Parse(await File.ReadAllTextAsync(BuildTimeDocumentPath(), Ct))!.AsObject();
    served.Remove("servers");

    Assert.True(JsonNode.DeepEquals(buildTime, served),
      "The document generated at build time (src/TaskFlow.Coordinator/openapi.json) differs from the one the running coordinator serves: " +
      "the BuildTimeOpenApi branches in Program.cs change what the document describes.");
  }

  private static string BuildTimeDocumentPath()
  {
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
    {
      if (File.Exists(Path.Combine(directory.FullName, "TaskFlow.slnx")))
      {
        return Path.Combine(directory.FullName, "src", "TaskFlow.Coordinator", "openapi.json");
      }
    }

    throw new InvalidOperationException($"TaskFlow.slnx was not found above {AppContext.BaseDirectory}.");
  }

  private static List<(string Event, string? Schema)> SseEventNames(JsonElement response) =>
    [.. response.GetProperty("content").GetProperty("text/event-stream").GetProperty("x-sse-events")
      .EnumerateObject().Select(e => (e.Name, e.Value.GetString()))];

  private static void AssertRange(JsonElement schema, int minimum, int maximum)
  {
    Assert.Equal(minimum, schema.GetProperty("minimum").GetInt32());
    Assert.Equal(maximum, schema.GetProperty("maximum").GetInt32());
  }

  private static List<string?> EnumValues(JsonElement schema) =>
    [.. schema.GetProperty("enum").EnumerateArray().Select(value => value.GetString())];

  [Fact]
  public async Task Scalar_IsServedInDevelopment()
  {
    using var response = await coordinator.Client.GetAsync("/scalar", Ct);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
  }

  [Fact]
  public async Task OutsideDevelopment_OpenApiIsServedAndScalarIsNot()
  {
    await using var factory = coordinator.Factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
    using var client = factory.CreateClient();

    using var openApi = await client.GetAsync("/openapi/v1.json", Ct);
    using var scalar = await client.GetAsync("/scalar", Ct);

    Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
    Assert.Equal(HttpStatusCode.NotFound, scalar.StatusCode);
  }
}
