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
