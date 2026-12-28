using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Coordinator.Monitoring;
using TaskFlow.Coordinator.Resources;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.IntegrationTests.Coordinator.Resources;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ResourceCleanupTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static DateTimeOffset Now()
  {
    var now = TimeProvider.System.GetUtcNow();
    return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
  }

  private static Resource UserResource(string status, long size, DateTimeOffset expiresAt) =>
    new()
    {
      Id = Guid.CreateVersion7(),
      Name = "file",
      Kind = ResourceKindNames.File,
      Status = status,
      Size = size,
      Sha256 = new string('0', 64),
      CreatedByKind = ResourceCreator.User,
      CreatedAt = expiresAt.AddDays(-7),
      ExpiresAt = expiresAt,
    };

  private static Resource JobOutput(long? size, DateTimeOffset expiresAt) =>
    new()
    {
      Id = Guid.CreateVersion7(),
      Name = "dist",
      Kind = ResourceKindNames.Directory,
      Status = ResourceStatus.Ready,
      Size = size,
      CreatedByKind = ResourceCreator.Job,
      CreatedByJobId = Guid.CreateVersion7(),
      CreatedByAttempt = 1,
      OutputName = "dist",
      CreatedAt = expiresAt.AddDays(-7),
      ExpiresAt = expiresAt,
    };

  private static async Task SeedAsync(IServiceProvider services, params Resource[] resources)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Resources.AddRange(resources);
    await db.SaveChangesAsync(Ct);
  }

  [Fact]
  public async Task Expired_resources_lose_their_rows_and_objects_and_fresh_ones_stay()
  {
    await using var factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    var storage = factory.Services.GetRequiredService<IObjectStorage>();
    var now = Now();
    var expired = Enumerable.Range(0, 3).Select(i => UserResource(ResourceStatus.Ready, 1, now.AddMinutes(-10 - i))).ToArray();
    var fresh = UserResource(ResourceStatus.Ready, 1, now.AddDays(1));
    await SeedAsync(factory.Services, [.. expired, fresh]);
    foreach (var resource in expired.Append(fresh))
    {
      await using var content = new MemoryStream([1]);
      await storage.PutAsync($"resources/{resource.Id}", content, 1, Ct);
    }

    await factory.Services.GetRequiredService<ResourceCleanup>().CleanupOnceAsync(Ct);

    await using var scope = factory.Services.CreateAsyncScope();
    var left = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Resources.Select(r => r.Id).ToListAsync(Ct);
    Assert.Equal([fresh.Id], left);
    foreach (var resource in expired)
    {
      Assert.Null(await storage.GetInfoAsync($"resources/{resource.Id}", Ct));
    }
    Assert.NotNull(await storage.GetInfoAsync($"resources/{fresh.Id}", Ct));
  }

  [Fact]
  public async Task Snapshot_counts_resources_by_status_and_creator_and_the_oldest_expired_one()
  {
    await using var factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    var now = Now();
    await SeedAsync(
      factory.Services,
      UserResource(ResourceStatus.Ready, 100, now.AddDays(1)),
      UserResource(ResourceStatus.Ready, 50, now.AddDays(1)),
      UserResource(ResourceStatus.Pending, 7, now.AddSeconds(-90)),
      JobOutput(1000, now.AddDays(1)),
      JobOutput(null, now.AddSeconds(-30)));

    await using var scope = factory.Services.CreateAsyncScope();
    var snapshot = await scope.ServiceProvider.GetRequiredService<ResourceSnapshotStore>().ReadAsync(now, Ct);

    Assert.Equal(
      [
        new ResourceGroup(ResourceStatus.Pending, ResourceCreator.User, 1, 7),
        new ResourceGroup(ResourceStatus.Ready, ResourceCreator.Job, 2, 1000),
        new ResourceGroup(ResourceStatus.Ready, ResourceCreator.User, 2, 150),
      ],
      snapshot.Groups.OrderBy(g => g.Status, StringComparer.Ordinal).ThenBy(g => g.CreatedBy, StringComparer.Ordinal));
    Assert.Equal(90, snapshot.CleanupLagSeconds, precision: 3);
  }
}
