using System.Net.Http.Json;
using System.Text.Json;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Workers;
using TaskFlow.Coordinator.Workers;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;

using WorkerRow = TaskFlow.Persistence.Entities.Worker;

namespace TaskFlow.IntegrationTests.Coordinator.Workers;

[Collection(InfraCollectionDefinition.Name)]
public sealed class WorkerRegistryTests(CoordinatorFixture coordinator, InfraFixture infra) : IClassFixture<CoordinatorFixture>
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

  private CoordinatorFactory Factory => coordinator.Factory;
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Heartbeat_ThroughTheBroker_InsertsThenUpdatesOneRow()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    await WaitUntilReadyAsync();
    var bus = Factory.Services.GetRequiredService<IBus>();
    var workerId = NewWorkerId();
    var jobId = Guid.CreateVersion7();
    var before = TimeProvider.System.GetUtcNow();

    await bus.Publish(new WorkerHeartbeat(workerId, "node-a", before), Ct);
    var first = await WaitForRowAsync(workerId, w => true);
    await bus.Publish(new WorkerHeartbeat(workerId, "node-b", before, 4, [jobId], new WorkerLimits(1024, 8192, 1000, 4000)), Ct);
    var second = await WaitForRowAsync(workerId, w => w.RunningJobIds.Contains(jobId));

    Assert.Equal(("node-a", 1), (first.Host, first.Slots));
    Assert.Empty(first.RunningJobIds);
    Assert.True(first.LastSeenAt >= before);
    Assert.Equal(("node-b", 4), (second.Host, second.Slots));
    Assert.Equal((null, null), (first.DefaultMemoryMiB, first.MaxCpuMillis));
    Assert.Equal(
      (1024, 8192, 1000, 4000),
      (second.DefaultMemoryMiB, second.MaxMemoryMiB, second.DefaultCpuMillis, second.MaxCpuMillis));
    Assert.True(second.LastSeenAt >= first.LastSeenAt);
    await using var scope = Factory.Services.CreateAsyncScope();
    Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Workers.CountAsync(w => w.Id == workerId, Ct));
  }

  [Fact]
  public async Task HeartbeatProcessedLast_Wins_EvenWithAnEarlierCoordinatorTime()
  {
    var workerId = NewWorkerId();
    var now = Now();
    var jobId = Guid.CreateVersion7();

    await UpsertAsync(new WorkerHeartbeat(workerId, "node", now), now);
    await UpsertAsync(new WorkerHeartbeat(workerId, "node", now, 4, [jobId]), now.AddSeconds(-3));

    var row = await ReadAsync(workerId);
    Assert.Equal(now.AddSeconds(-3), row?.LastSeenAt);
    Assert.NotNull(row);
    Assert.Equal([jobId], row.RunningJobIds);
  }

  [Fact]
  public async Task ListWorkers_OrdersByIdBytewise_RegardlessOfTheDatabaseCollation()
  {
    var now = Now();
    var prefix = NewWorkerId();
    string[] ids = [$"{prefix}-b", $"{prefix}a", $"{prefix}-A", $"{prefix}_a"];
    foreach (var id in ids)
    {
      await UpsertAsync(new WorkerHeartbeat(id, "node", now), now);
    }

    var workers = await coordinator.Client.GetFromJsonAsync<List<WorkerHttpResponse>>("/api/workers", Ct);

    Assert.NotNull(workers);
    Assert.Equal(ids.Order(StringComparer.Ordinal), workers.Select(w => w.Id).Where(id => id.StartsWith(prefix, StringComparison.Ordinal)));
  }

  [Fact]
  public async Task ConcurrentHeartbeats_OfOneWorker_GiveOneRowWithoutErrors()
  {
    var workerId = NewWorkerId();
    var now = Now();

    await Parallel.ForAsync(0, 50, Ct, async (i, ct) =>
    {
      await using var scope = Factory.Services.CreateAsyncScope();
      await scope.ServiceProvider.GetRequiredService<WorkerStore>()
        .UpsertAsync(new WorkerHeartbeat(workerId, "node", now), now.AddMilliseconds(i), ct);
    });

    await using var scope = Factory.Services.CreateAsyncScope();
    Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Workers.CountAsync(w => w.Id == workerId, Ct));
  }

  [Fact]
  public async Task ListWorkers_ShowsOnlyWorkersSeenWithinTheAliveWindow_OrderedById()
  {
    var now = Now();
    var prefix = NewWorkerId();
    var jobId = Guid.CreateVersion7();
    await UpsertAsync(new WorkerHeartbeat($"{prefix}-b", "node-2", now), now.AddSeconds(-1));
    await UpsertAsync(new WorkerHeartbeat($"{prefix}-a", "node-1", now, 4, [jobId], new WorkerLimits(512, 4096, 500, 2000)), now.AddSeconds(-2));
    await UpsertAsync(new WorkerHeartbeat($"{prefix}-c", "node-3", now), now.AddSeconds(-16));

    var workers = await coordinator.Client.GetFromJsonAsync<List<WorkerHttpResponse>>("/api/workers", Ct);

    Assert.NotNull(workers);
    var mine = workers.Where(w => w.Id.StartsWith(prefix, StringComparison.Ordinal)).ToList();
    Assert.Equal([$"{prefix}-a", $"{prefix}-b"], mine.Select(w => w.Id));
    Assert.Equal(("node-1", 4, now.AddSeconds(-2)), (mine[0].Host, mine[0].Slots, mine[0].LastSeenAt));
    Assert.Equal([jobId], mine[0].RunningJobIds);
    Assert.Empty(mine[1].RunningJobIds);
    Assert.Equal(new WorkerLimitsHttpResponse(512, 4096, 500, 2000), mine[0].Limits);
    Assert.Null(mine[1].Limits);
    Assert.Equal(workers.Select(w => w.Id).Order(StringComparer.Ordinal), workers.Select(w => w.Id));
  }

  [Fact]
  public async Task Cleanup_DeletesWorkersNotSeenForLongerThanTheRetention()
  {
    var now = Now();
    var old = NewWorkerId();
    var recent = NewWorkerId();
    await UpsertAsync(new WorkerHeartbeat(old, "node", now), now.AddHours(-2));
    await UpsertAsync(new WorkerHeartbeat(recent, "node", now), now.AddMinutes(-10));

    await using var factory = Factory.WithWebHostBuilder(b => b.UseSetting("Workers:CleanupInterval", "00:00:01"));
    _ = factory.Services;

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(Timeout);
    while (await ReadAsync(old) is not null)
    {
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
    Assert.NotNull(await ReadAsync(recent));
  }

  [Fact]
  public async Task HeartbeatQueue_IsAQuorumQueue()
  {
    await WaitUntilReadyAsync();

    var queues = await infra.RabbitMq.ExecAsync(["rabbitmqctl", "list_queues", "-p", Factory.VHost, "--quiet", "--no-table-headers", "name", "type"], Ct);

    Assert.Contains(queues.Stdout.Split('\n'), line => line.Split('\t') is ["worker-heartbeat", "quorum"]);
  }

  [Fact]
  public async Task OpenApiDocument_DescribesListWorkers()
  {
    using var document = JsonDocument.Parse(await coordinator.Client.GetStringAsync("/openapi/v1.json", Ct));
    var root = document.RootElement;

    var schema = root.GetProperty("paths").GetProperty("/api/workers").GetProperty("get")
      .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema");
    Assert.Equal("array", schema.GetProperty("type").GetString());
    Assert.Equal("#/components/schemas/WorkerHttpResponse", schema.GetProperty("items").GetProperty("$ref").GetString());
    var properties = root.GetProperty("components").GetProperty("schemas").GetProperty("WorkerHttpResponse").GetProperty("properties");
    Assert.Equal(["id", "host", "slots", "runningJobIds", "limits", "lastSeenAt"], properties.EnumerateObject().Select(p => p.Name));
  }

  private static DateTimeOffset Now()
  {
    var now = TimeProvider.System.GetUtcNow();
    return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
  }

  private static string NewWorkerId() => $"test-worker-{Guid.CreateVersion7():N}";

  private async Task UpsertAsync(WorkerHeartbeat heartbeat, DateTimeOffset seenAt)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<WorkerStore>().UpsertAsync(heartbeat, seenAt, Ct);
  }

  private async Task<WorkerRow?> ReadAsync(string workerId)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Workers
      .AsNoTracking()
      .SingleOrDefaultAsync(w => w.Id == workerId, Ct);
  }

  private async Task<WorkerRow> WaitForRowAsync(string workerId, Func<WorkerRow, bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(Timeout);
    while (true)
    {
      if (await ReadAsync(workerId) is { } row && condition(row))
      {
        return row;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
    }
  }

  private async Task WaitUntilReadyAsync()
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(Timeout * 2);
    while (true)
    {
      using var response = await coordinator.Client.GetAsync("/healthz/ready", timeout.Token);
      if (response.IsSuccessStatusCode)
      {
        return;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
  }
}
