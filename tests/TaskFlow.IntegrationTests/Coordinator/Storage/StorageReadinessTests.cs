using System.Net;

using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.IntegrationTests.Coordinator.Storage;

[Collection(InfraCollectionDefinition.Name)]
public sealed class StorageReadinessTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Coordinator_is_ready_with_its_bucket_and_not_ready_without_one()
  {
    await using var factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    await using var withoutBucket = factory.WithWebHostBuilder(builder =>
      builder.UseSetting($"{StorageOptions.SectionName}:{nameof(StorageOptions.Bucket)}", "no-such-bucket"));

    using var ready = await factory.CreateClient().GetAsync("/healthz/ready", Ct);
    using var notReady = await withoutBucket.CreateClient().GetAsync("/healthz/ready", Ct);

    Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    Assert.Equal(HttpStatusCode.ServiceUnavailable, notReady.StatusCode);
  }
}
