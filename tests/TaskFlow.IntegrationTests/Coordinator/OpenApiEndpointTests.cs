using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;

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
