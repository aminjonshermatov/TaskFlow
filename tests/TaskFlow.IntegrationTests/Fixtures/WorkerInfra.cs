using System.Globalization;
using System.Text.Json.Nodes;

using MassTransit;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using RabbitMQ.Client;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Migrator;
using TaskFlow.ServiceDefaults;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Pauses;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Logs;
using TaskFlow.Worker.Messaging;
using TaskFlow.Worker.Protocol;
using TaskFlow.Worker.Terminals;

namespace TaskFlow.IntegrationTests.Fixtures;

internal static class WorkerInfra
{
  public const string WorkerId = "worker-1";

  public static readonly string RunJobQueueName = KebabCaseEndpointNameFormatter.Instance.Message<RunJob>();
  public static readonly string RunJobErrorQueueName = $"{RunJobQueueName}_error";

  public static Guid? ReadJobId(ReadOnlyMemory<byte> body) =>
    JsonNode.Parse(body.Span)?["message"]?["jobId"]?.GetValue<Guid>();

  extension(InfraFixture infra)
  {
    public Task EnsureMessagingTopologyAsync(CancellationToken ct) =>
      infra.EnsureMessagingTopologyAsync(InfraFixture.RootVHost, ct);

    public Task EnsureMessagingTopologyAsync(string vhost, CancellationToken ct) =>
      DatabaseAndMessagingInitializer.ConfigureRabbitMqAsync(
        infra.CreateRabbitMqOptions(vhost),
        new BackoffOptions { MaxRetry = 2, InitialDelayInSeconds = 1 },
        TimeProvider.System,
        NullLogger.Instance,
        ct);

    public Task PrepareRunJobQueueAsync(CancellationToken ct) =>
      infra.PrepareRunJobQueueAsync(InfraFixture.RootVHost, ct);

    public async Task PrepareRunJobQueueAsync(string vhost, CancellationToken ct)
    {
      await infra.EnsureMessagingTopologyAsync(vhost, ct);

      await using var connection = await infra.CreateRabbitConnectionAsync(vhost, ct);
      await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
      await channel.QueuePurgeAsync(RunJobQueueName, ct);
    }

    public async Task<uint> CountRunJobMessagesAsync(CancellationToken ct)
    {
      await using var connection = await infra.CreateRabbitConnectionAsync(ct);
      await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
      var queue = await channel.QueueDeclarePassiveAsync(RunJobQueueName, ct);
      return queue.MessageCount;
    }

    public async Task SendRunJobAsync(RunJob message, CancellationToken ct)
    {
      var bus = infra.CreateBus();
      await bus.StartAsync(ct);
      try
      {
        var endpoint = await bus.GetSendEndpoint(new Uri($"queue:{RunJobQueueName}?bind=false"));
        await endpoint.Send(message, ct);
      }
      finally
      {
        await bus.StopAsync(CancellationToken.None);
      }
    }

    public IBusControl CreateBus(Action<IRabbitMqBusFactoryConfigurator>? configure = null) =>
      infra.CreateBus(InfraFixture.RootVHost, configure);

    public IBusControl CreateBus(string vhost, Action<IRabbitMqBusFactoryConfigurator>? configure = null)
    {
      var rabbit = infra.CreateRabbitMqOptions(vhost);
      return Bus.Factory.CreateUsingRabbitMq(cfg =>
      {
        cfg.Host(rabbit.Host, rabbit.Port, rabbit.VHost, "test-bus", h =>
        {
          h.Username(rabbit.Username);
          h.Password(rabbit.Password);
        });
        configure?.Invoke(cfg);
      });
    }

    public Task<IConnection> CreateRabbitConnectionAsync(CancellationToken ct) =>
      infra.CreateRabbitConnectionAsync(InfraFixture.RootVHost, ct);

    public Task<IConnection> CreateRabbitConnectionAsync(string vhost, CancellationToken ct)
    {
      var rabbit = infra.CreateRabbitMqOptions(vhost);
      var factory = new ConnectionFactory
      {
        HostName = rabbit.Host,
        Port = rabbit.Port,
        VirtualHost = rabbit.VHost,
        UserName = rabbit.Username,
        Password = rabbit.Password,
      };
      return factory.CreateConnectionAsync(ct);
    }

    public IHost BuildWorkerHost(
      IProcessRunner runner,
      IReadOnlyDictionary<string, string?>? settings = null,
      Action<IBusRegistrationConfigurator>? configureBus = null,
      Action<IServiceCollection>? configureServices = null)
    {
      var rabbit = infra.CreateRabbitMqOptions();
      var builder = Host.CreateApplicationBuilder();
      builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
      {
        ["RabbitMq:Host"] = rabbit.Host,
        ["RabbitMq:Port"] = rabbit.Port.ToString(CultureInfo.InvariantCulture),
        ["RabbitMq:VHost"] = rabbit.VHost,
        ["RabbitMq:Username"] = rabbit.Username,
        ["RabbitMq:Password"] = rabbit.Password,
        ["RabbitMq:StreamPort"] = rabbit.StreamPort.ToString(CultureInfo.InvariantCulture),
        ["RabbitMq:StreamAddressResolver"] = rabbit.StreamAddressResolver.ToString(),
      });
      if (settings is not null)
      {
        builder.Configuration.AddInMemoryCollection(settings);
      }

      builder.AddServiceDefaults();
      builder.AddMessaging(c =>
      {
        c.AddWorkerConsumers();
        configureBus?.Invoke(c);
      });
      builder.Services.AddTerminals();
      builder.Services.AddSandboxHolds();
      builder.Services.AddWorkerSlots();
      builder.Services.AddWorkerShutdown();
      builder.Services.AddJobCancellation();
      builder.Services.Replace(ServiceDescriptor.Singleton<IAttemptStartCheck, AlwaysStartCheck>());
      builder.Services.AddJobLogs();
      builder.Services
        .AddSingleton(runner)
        .AddSingleton<AttemptPauses>()
        .AddSingleton(new WorkerIdentity(WorkerId))
        .AddSingleton<WorkerMetrics>()
        .AddSingleton<IConnectionWatcher, ConnectionWatcher>()
        .AddSingleton(TimeProvider.System);
      builder.Services.AddOptions<MassTransitHostOptions>().Configure(o => o.WaitUntilStarted = true);
      configureServices?.Invoke(builder.Services);

      return builder.Build();
    }
  }

  private sealed class AlwaysStartCheck : IAttemptStartCheck
  {
    public Task<AttemptStartDecision?> CheckAsync(Guid jobId, int attempt, CancellationToken ct) =>
      Task.FromResult<AttemptStartDecision?>(new AttemptStartDecision(jobId, attempt, AttemptStartVerdict.Start));
  }
}
