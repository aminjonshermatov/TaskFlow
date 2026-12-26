using System.Globalization;

using DotNet.Testcontainers.Containers;

using MassTransit;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;
using TaskFlow.ServiceDefaults.Options;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace TaskFlow.IntegrationTests.Fixtures;

public sealed class InfraFixture : IAsyncLifetime
{
  public PostgreSqlContainer Postgres { get; } = new PostgreSqlBuilder(Constants.Postgres.DockerImage)
    .WithUsername(Constants.Postgres.Username)
    .WithPassword(Constants.Postgres.Password)
    .WithCommand("-c", "max_connections=500")
    .Build();

  public RabbitMqContainer RabbitMq { get; } = new RabbitMqBuilder(Constants.RabbitMq.DockerImage)
    .WithUsername(Constants.RabbitMq.Username)
    .WithPassword(Constants.RabbitMq.Password)
    .WithResourceMapping(
      new FileInfo(Path.Combine(AppContext.BaseDirectory, "rabbitmq", "enabled_plugins")),
      new FileInfo("/etc/rabbitmq/enabled_plugins"))
    .WithPortBinding(StreamPort, assignRandomHostPort: true)
    .Build();

  private const int StreamPort = 5552;

  public RabbitMqOptions CreateRabbitMqOptions()
  {
    return new RabbitMqOptions
    {
      Host = RabbitMq.Hostname,
      Port = RabbitMq.GetMappedPublicPort(5672),
      Username = Constants.RabbitMq.Username,
      Password = Constants.RabbitMq.Password,
      StreamPort = RabbitMq.GetMappedPublicPort(StreamPort),
      StreamAddressResolver = true,
    };
  }

  public async ValueTask InitializeAsync()
  {
    await Task.WhenAll(
      Postgres.StartAsync(),
      RabbitMq.StartAsync()
    );
  }

  public async ValueTask DisposeAsync()
  {
    await SaveContainerLogsAsync();
    await Task.WhenAll(
      Postgres.DisposeAsync().AsTask(),
      RabbitMq.DisposeAsync().AsTask()
    );
  }

  private async Task SaveContainerLogsAsync()
  {
    if (ResultsDirectory() is not { } directory)
    {
      return;
    }

    try
    {
      Directory.CreateDirectory(directory);
      foreach (var (name, container) in new (string, IContainer)[] { ("rabbitmq", RabbitMq), ("postgres", Postgres) })
      {
        var (stdout, stderr) = await container.GetLogsAsync(ct: CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(directory, $"integration-{name}.log"), stdout + stderr);
      }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException or Docker.DotNet.DockerApiException)
    {
      await Console.Error.WriteLineAsync($"Container logs were not saved: {error.Message}");
    }
  }

  private static string? ResultsDirectory()
  {
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
    {
      if (File.Exists(Path.Combine(directory.FullName, "TaskFlow.slnx")))
      {
        return Path.Combine(directory.FullName, "TestResults");
      }
    }
    return null;
  }

  public async Task<string> CreateDatabaseAsync(CancellationToken ct)
  {
    var connectionString = Postgres.GetConnectionString();
    var dbName = $"test_{Guid.CreateVersion7():N}";

    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync(ct);

    await using var command = new NpgsqlCommand($"""create database "{dbName}" """, connection);
    await command.ExecuteNonQueryAsync(ct);

    return new NpgsqlConnectionStringBuilder(connectionString) { Database = dbName }.ConnectionString;
  }

  public Task<IHost> BuildHostAsync(Action<IServiceCollection>? configureServices = null, CancellationToken ct = default) =>
    BuildHostAsync(new Dictionary<string, string?>(), configureServices, ct);

  public async Task<IHost> BuildHostAsync(
    IReadOnlyDictionary<string, string?> settings,
    Action<IServiceCollection>? configureServices,
    CancellationToken ct)
  {
    var rabbit = CreateRabbitMqOptions();
    var builder = Host.CreateApplicationBuilder();
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
      ["Postgres:ConnectionString"] = settings.GetValueOrDefault("Postgres:ConnectionString") ?? await CreateDatabaseAsync(ct),
      ["RabbitMq:Host"] = rabbit.Host,
      ["RabbitMq:Port"] = rabbit.Port.ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:Username"] = rabbit.Username,
      ["RabbitMq:Password"] = rabbit.Password,
      ["RabbitMq:StreamPort"] = rabbit.StreamPort.ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:StreamAddressResolver"] = rabbit.StreamAddressResolver.ToString(),
    });
    builder.Configuration.AddInMemoryCollection(settings);

    builder.AddServiceDefaults();
    builder.AddPostgres();
    builder.AddMessaging(c => c.AddSagas());
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddOptions<MassTransitHostOptions>().Configure(ops => ops.WaitUntilStarted = true);
    configureServices?.Invoke(builder.Services);

    return builder.Build();
  }
}

[CollectionDefinition(Name)]
public class InfraCollectionDefinition : ICollectionFixture<InfraFixture>
{
  public const string Name = "Infra";
}
