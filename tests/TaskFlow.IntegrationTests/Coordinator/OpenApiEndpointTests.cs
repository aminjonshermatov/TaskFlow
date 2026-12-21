using System.Net;
using System.Text.Json;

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
    Assert.Contains("timed_out", EnumValues(parameters["status"]));
    Assert.True(list.GetProperty("responses").TryGetProperty("503", out _));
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
      ["#/components/schemas/JobUpdatedHttpResponse", "#/components/schemas/SsePingHttpResponse"],
      events.EnumerateArray().Select(e => e.GetProperty("$ref").GetString()));

    var update = root.GetProperty("components").GetProperty("schemas").GetProperty("JobUpdatedHttpResponse").GetProperty("properties");
    Assert.Equal(["jobId", "status", "attempt"], update.EnumerateObject().Select(p => p.Name));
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
