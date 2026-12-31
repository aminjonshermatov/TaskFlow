using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

using MassTransit;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Npgsql;

using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Storage;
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
    .WithPortBinding(ManagementPort, assignRandomHostPort: true)
    .Build();

  public IContainer Storage { get; } = new ContainerBuilder(Constants.Storage.DockerImage)
    .WithCommand("server", "-s3", "-dir=/data", "-master.telemetry=false")
    .WithEnvironment("AWS_ACCESS_KEY_ID", Constants.Storage.AccessKey)
    .WithEnvironment("AWS_SECRET_ACCESS_KEY", Constants.Storage.SecretKey)
    .WithPortBinding(Constants.Storage.S3Port, assignRandomHostPort: true)
    .WithWaitStrategy(Wait.ForUnixContainer()
      .UntilHttpRequestIsSucceeded(request => request.ForPort(Constants.Storage.S3Port).ForPath("/healthz")))
    .Build();

  public const string RootVHost = "/";

  public IReadOnlyDictionary<string, string?> StorageSettings(string bucket = Constants.Storage.Bucket) =>
    new Dictionary<string, string?>
    {
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.Endpoint)}"] =
        $"http://{Storage.Hostname}:{Storage.GetMappedPublicPort(Constants.Storage.S3Port)}",
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.AccessKey)}"] = Constants.Storage.AccessKey,
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.SecretKey)}"] = Constants.Storage.SecretKey,
      [$"{StorageOptions.SectionName}:{nameof(StorageOptions.Bucket)}"] = bucket,
    };

  public IHost CreateStorageHost(
    IReadOnlyDictionary<string, string?>? settings = null,
    Action<IServiceCollection>? configureServices = null)
  {
    var builder = Host.CreateApplicationBuilder();
    builder.Configuration.AddInMemoryCollection(settings ?? StorageSettings());
    builder.AddObjectStorage();
    configureServices?.Invoke(builder.Services);
    return builder.Build();
  }

  private const int StreamPort = 5552;
  private const int ManagementPort = 15672;
  private static readonly TimeSpan ManagementTimeout = TimeSpan.FromSeconds(10);

  private HttpClient? _management;

  private HttpClient Management =>
    _management ?? throw new InvalidOperationException("The RabbitMQ container has not started yet.");

  public RabbitMqOptions CreateRabbitMqOptions(string vhost = RootVHost)
  {
    return new RabbitMqOptions
    {
      Host = RabbitMq.Hostname,
      Port = RabbitMq.GetMappedPublicPort(5672),
      VHost = vhost,
      Username = Constants.RabbitMq.Username,
      Password = Constants.RabbitMq.Password,
      StreamPort = RabbitMq.GetMappedPublicPort(StreamPort),
      StreamAddressResolver = true,
    };
  }

  public static string VHostOf(string postgresConnectionString) =>
    new NpgsqlConnectionStringBuilder(postgresConnectionString).Database
    ?? throw new ArgumentException("The connection string names no database.", nameof(postgresConnectionString));

  public static string VHostOf(IHost host) =>
    host.Services.GetRequiredService<IOptions<RabbitMqOptions>>().Value.VHost;

  private HttpClient CreateManagementClient() =>
    new()
    {
      BaseAddress = new Uri($"http://{RabbitMq.Hostname}:{RabbitMq.GetMappedPublicPort(ManagementPort)}/api/"),
      Timeout = ManagementTimeout,
      DefaultRequestHeaders =
      {
        Authorization = new AuthenticationHeaderValue(
          "Basic",
          Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Constants.RabbitMq.Username}:{Constants.RabbitMq.Password}"))),
      },
    };

  public async Task<IReadOnlyList<string>> ListQueuesAsync(string vhost, CancellationToken ct)
  {
    using var queues = JsonDocument.Parse(await Management.GetStringAsync($"queues/{Uri.EscapeDataString(vhost)}?columns=name", ct));
    return [.. queues.RootElement.EnumerateArray().Select(queue => queue.GetProperty("name").GetString()!)];
  }

  private async Task CreateVHostAsync(string vhost, CancellationToken ct)
  {
    var name = Uri.EscapeDataString(vhost);
    using var created = await Management.PutAsync($"vhosts/{name}", content: null, ct);
    created.EnsureSuccessStatusCode();
    using var permitted = await Management.PutAsJsonAsync(
      $"permissions/{name}/{Uri.EscapeDataString(Constants.RabbitMq.Username)}",
      new { configure = ".*", write = ".*", read = ".*" },
      ct);
    permitted.EnsureSuccessStatusCode();
  }

  private static readonly TimeSpan DiagnosticsInterval = TimeSpan.FromSeconds(15);

  private readonly CancellationTokenSource _stopDiagnostics = new();
  private Task _diagnostics = Task.CompletedTask;

  public async ValueTask InitializeAsync()
  {
    await Task.WhenAll(
      Postgres.StartAsync(),
      RabbitMq.StartAsync(),
      Storage.StartAsync()
    );
    _management = CreateManagementClient();
    using (var storageHost = CreateStorageHost())
    {
      await storageHost.Services.GetRequiredService<IObjectStorage>().EnsureBucketAsync(CancellationToken.None);
    }
    _diagnostics = SaveDiagnosticsPeriodicallyAsync(_stopDiagnostics.Token);
  }

  public async ValueTask DisposeAsync()
  {
    await _stopDiagnostics.CancelAsync();
    await _diagnostics;
    _stopDiagnostics.Dispose();
    await SaveContainerLogsAsync();
    _management?.Dispose();
    await Task.WhenAll(
      Postgres.DisposeAsync().AsTask(),
      RabbitMq.DisposeAsync().AsTask(),
      Storage.DisposeAsync().AsTask()
    );
  }

  private async Task SaveDiagnosticsPeriodicallyAsync(CancellationToken ct)
  {
    using var timer = new PeriodicTimer(DiagnosticsInterval);
    try
    {
      while (await timer.WaitForNextTickAsync(ct))
      {
        await SaveBrokerStateAsync();
        await SaveContainerLogsAsync();
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
  }

  private async Task SaveBrokerStateAsync()
  {
    if (ResultsDirectory() is not { } directory)
    {
      return;
    }

    try
    {
      using var queues = JsonDocument.Parse(await Management.GetStringAsync(
        "queues?columns=vhost,name,messages,messages_unacknowledged,consumers"));
      using var consumers = JsonDocument.Parse(await Management.GetStringAsync("consumers"));
      var state = new StringBuilder($"=== {TimeProvider.System.GetUtcNow():O}\n--- busy queues (vhost, name, messages, unacked, consumers)\n");
      foreach (var queue in queues.RootElement.EnumerateArray())
      {
        var messages = queue.GetProperty("messages").GetInt64();
        var count = queue.GetProperty("consumers").GetInt32();
        if (messages > 0 || count > 0)
        {
          state.Append(CultureInfo.InvariantCulture,
            $"{queue.GetProperty("vhost")}\t{queue.GetProperty("name")}\t{messages}\t{queue.GetProperty("messages_unacknowledged")}\t{count}\n");
        }
      }
      state.Append("--- consumers (vhost, queue, connection, tag)\n");
      foreach (var consumer in consumers.RootElement.EnumerateArray())
      {
        var queue = consumer.GetProperty("queue");
        state.Append(CultureInfo.InvariantCulture,
          $"{queue.GetProperty("vhost")}\t{queue.GetProperty("name")}\t{consumer.GetProperty("channel_details").GetProperty("connection_name")}\t{consumer.GetProperty("consumer_tag")}\n");
      }
      Directory.CreateDirectory(directory);
      await File.AppendAllTextAsync(Path.Combine(directory, "integration-rabbitmq-state.log"), state.Append('\n').ToString());
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
    {
      await Console.Error.WriteLineAsync($"Broker state was not saved: {error.Message}");
    }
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
      foreach (var (name, container) in new (string, IContainer)[] { ("rabbitmq", RabbitMq), ("postgres", Postgres), ("storage", Storage) })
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
    await CreateVHostAsync(dbName, ct);

    return new NpgsqlConnectionStringBuilder(connectionString) { Database = dbName }.ConnectionString;
  }

  public Task<IHost> BuildHostAsync(Action<IServiceCollection>? configureServices = null, CancellationToken ct = default) =>
    BuildHostAsync(new Dictionary<string, string?>(), configureServices, ct);

  public async Task<IHost> BuildHostAsync(
    IReadOnlyDictionary<string, string?> settings,
    Action<IServiceCollection>? configureServices,
    CancellationToken ct)
  {
    var connectionString = settings.GetValueOrDefault("Postgres:ConnectionString") ?? await CreateDatabaseAsync(ct);
    var rabbit = CreateRabbitMqOptions(VHostOf(connectionString));
    var builder = Host.CreateApplicationBuilder();
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
      ["Postgres:ConnectionString"] = connectionString,
      ["RabbitMq:Host"] = rabbit.Host,
      ["RabbitMq:VHost"] = rabbit.VHost,
      ["RabbitMq:Port"] = rabbit.Port.ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:Username"] = rabbit.Username,
      ["RabbitMq:Password"] = rabbit.Password,
      ["RabbitMq:StreamPort"] = rabbit.StreamPort.ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:StreamAddressResolver"] = rabbit.StreamAddressResolver.ToString(),
    });
    builder.Configuration.AddInMemoryCollection(StorageSettings());
    builder.Configuration.AddInMemoryCollection(settings);

    builder.AddObjectStorage();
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
