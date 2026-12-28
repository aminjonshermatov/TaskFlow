using System.Text.Json.Nodes;

using Amazon.S3;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Migrator;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.IntegrationTests.Migrator;

[Collection(InfraCollectionDefinition.Name)]
public sealed class MigratorTests(InfraFixture infraFixture)
{
  private readonly string _bucket = $"migrator-{Guid.CreateVersion7():N}"[..30];

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Initialize_OnEmptyDatabase_AppliesMigrationAndCreatesStream()
  {
    await using var dbContext = MakeDbContext(await infraFixture.CreateDatabaseAsync(Ct));

    await RunMigrationAsync(dbContext, Ct);
    await AssertMigrationAsync(dbContext, Ct);
  }

  [Fact]
  public async Task Initialize_RunTwice_IsIdempotent()
  {
    var connectionString = await infraFixture.CreateDatabaseAsync(Ct);

    for (int i = 0; i < 2; ++i)
    {
      await using var dbContext = MakeDbContext(connectionString);
      await RunMigrationAsync(dbContext, Ct);
      await AssertMigrationAsync(dbContext, Ct);
    }
  }

  [Fact]
  public async Task Bucket_creation_with_wrong_keys_fails_at_once_instead_of_retrying()
  {
    var settings = new Dictionary<string, string?>(infraFixture.StorageSettings(_bucket))
    {
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.SecretKey)}"] = "wrong-secret",
    };
    using var storageHost = infraFixture.CreateStorageHost(settings);
    var backoffOptions = new BackoffOptions { MaxRetry = 3, InitialDelayInSeconds = 30 };

    await Assert.ThrowsAsync<AmazonS3Exception>(() => DatabaseAndMessagingInitializer.CreateStorageBucketAsync(
      storageHost.Services.GetRequiredService<IObjectStorage>(),
      backoffOptions,
      TimeProvider.System,
      NullLogger.Instance,
      Ct));
  }

  private static TaskFlowDbContext MakeDbContext(string connectionString)
  {
    var optionsBuilder = new DbContextOptionsBuilder<TaskFlowDbContext>();
    TaskFlowDbContext.ConfigureOptions(optionsBuilder, connectionString);
    return new TaskFlowDbContext(optionsBuilder.Options);
  }

  private async Task RunMigrationAsync(TaskFlowDbContext dbContext, CancellationToken ct)
  {
    var backoffOptions = new BackoffOptions
    {
      MaxRetry = 2,
      InitialDelayInSeconds = 1
    };

    await DatabaseAndMessagingInitializer.MakeDatabaseMigrationsAsync(
      dbContext,
      backoffOptions,
      TimeProvider.System,
      NullLogger.Instance,
      ct);
    await DatabaseAndMessagingInitializer.ConfigureRabbitMqAsync(
      infraFixture.CreateRabbitMqOptions(),
      backoffOptions,
      TimeProvider.System,
      NullLogger.Instance,
      ct);
    using var storageHost = infraFixture.CreateStorageHost(infraFixture.StorageSettings(_bucket));
    await DatabaseAndMessagingInitializer.CreateStorageBucketAsync(
      storageHost.Services.GetRequiredService<IObjectStorage>(),
      backoffOptions,
      TimeProvider.System,
      NullLogger.Instance,
      ct);
  }

  private async Task AssertMigrationAsync(TaskFlowDbContext dbContext, CancellationToken ct)
  {
    using (var storageHost = infraFixture.CreateStorageHost(infraFixture.StorageSettings(_bucket)))
    {
      Assert.True(await storageHost.Services.GetRequiredService<IObjectStorage>().IsAvailableAsync(ct));
    }

    Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync(ct));

    var tablesQuery = dbContext.Database.SqlQuery<string>($"""select table_name as "Value" from information_schema.tables where table_schema = 'public'""");
    HashSet<string> expected = ["inbox_state", "outbox_state", "outbox_message"];
    Assert.Superset(expected, await tablesQuery.ToHashSetAsync(ct));

    var execResult =
      await infraFixture.RabbitMq.ExecAsync(["rabbitmqctl", "list_queues", "name", "type", "arguments", "--formatter", "json"], ct);
    Assert.True(execResult.ExitCode == 0, execResult.Stderr);
    var queues = JsonNode.Parse(execResult.Stdout)?.AsArray() ?? [];
    Assert.Contains(queues, queue =>
      queue?["name"]?.GetValue<string>() == JobLogStream.StreamName && queue?["type"]?.GetValue<string>() == "stream");

    var runJob = KebabCaseEndpointNameFormatter.Instance.Message<RunJob>();
    var runJobQueue = queues.Single(q => q?["name"]?.GetValue<string>() == runJob);
    Assert.NotNull(runJobQueue);
    Assert.Equal("quorum", runJobQueue["type"]?.GetValue<string>());
    long timeout = (runJobQueue?["arguments"]?.AsArray() ?? [])
      .Select(a => a!.AsArray())
      .Single(a => a[0]!.GetValue<string>() == "x-consumer-timeout")
      [2]!.GetValue<long>();
    Assert.Equal(RunJobQueue.ConsumerTimeout.TotalMilliseconds, timeout);

    var bindingsResult = await infraFixture.RabbitMq.ExecAsync(
      ["rabbitmqctl", "list_bindings", "source_name", "destination_name", "destination_kind", "--formatter", "json"], ct);
    Assert.True(bindingsResult.ExitCode == 0, bindingsResult.Stderr);
    var bindings = JsonNode.Parse(bindingsResult.Stdout)?.AsArray() ?? [];
    Assert.Contains(bindings,
      binding => binding?["source_name"]?.GetValue<string>() == runJob
                 && binding?["destination_name"]?.GetValue<string>() == runJob
                 && binding?["destination_kind"]?.GetValue<string>() == "queue");
  }
}
