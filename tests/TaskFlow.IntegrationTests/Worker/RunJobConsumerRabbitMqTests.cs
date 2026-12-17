using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

using MassTransit;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Migrator;
using TaskFlow.ServiceDefaults;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunJobConsumerRabbitMqTests(InfraFixture infra)
{
  private const string WorkerId = "worker-1";
  private const int Attempt = 2;

  private static readonly string RunJobQueueName = KebabCaseEndpointNameFormatter.Instance.Message<RunJob>();
  private static readonly string RunJobErrorQueueName = $"{RunJobQueueName}_error";
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task RedeliveredRunJob_IsReportedAsAttemptLost_AndNotExecuted()
  {
    var jobId = Guid.CreateVersion7();
    await PrepareRunJobQueueAsync();
    await SendRunJobAsync(jobId);

    await using (var connection = await CreateConnectionAsync())
    await using (var channel = await connection.CreateChannelAsync(cancellationToken: Ct))
    {
      var delivery = await channel.BasicGetAsync(RunJobQueueName, autoAck: false, Ct);
      Assert.NotNull(delivery);
      Assert.False(delivery.Redelivered);
      Assert.Equal(jobId, ReadJobId(delivery.Body));
      await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, Ct);
    }

    var runner = new CountingProcessRunner(fail: false);
    var events = new ObservedEvents();
    using var host = await StartWorkerAsync(runner, events);
    try
    {
      var lost = await events.WaitForAsync<AttemptLost>(e => e.JobId == jobId);

      Assert.Equal(new AttemptLost(jobId, Attempt, WorkerId), lost);
      Assert.Equal(0, runner.Calls);
      Assert.DoesNotContain(events.Of<JobStarted>(), e => e.JobId == jobId);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task ConsumerException_MovesRunJobToErrorQueue_WithoutRunningTheCommandAgain()
  {
    var jobId = Guid.CreateVersion7();
    await PrepareRunJobQueueAsync();

    var runner = new CountingProcessRunner(fail: true);
    using var host = await StartWorkerAsync(runner, new ObservedEvents());
    try
    {
      await SendRunJobAsync(jobId);

      await WaitForRunJobInErrorQueueAsync(jobId);
      Assert.Equal(1, runner.Calls);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private async Task PrepareRunJobQueueAsync()
  {
    await DatabaseAndMessagingInitializer.ConfigureRabbitMqAsync(
      infra.CreateRabbitMqOptions(),
      new BackoffOptions { MaxRetry = 2, InitialDelayInSeconds = 1 },
      TimeProvider.System,
      NullLogger.Instance,
      Ct);

    await using var connection = await CreateConnectionAsync();
    await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);
    await channel.QueuePurgeAsync(RunJobQueueName, Ct);
  }

  private async Task SendRunJobAsync(Guid jobId)
  {
    var rabbit = infra.CreateRabbitMqOptions();
    var bus = Bus.Factory.CreateUsingRabbitMq(cfg => cfg.Host(rabbit.Host, rabbit.Port, rabbit.VHost, "test-sender", h =>
    {
      h.Username(rabbit.Username);
      h.Password(rabbit.Password);
    }));

    await bus.StartAsync(Ct);
    try
    {
      var endpoint = await bus.GetSendEndpoint(new Uri($"queue:{RunJobQueueName}?bind=false"));
      await endpoint.Send(new RunJob(jobId, Attempt, "echo hello", TimeoutSeconds: 30), Ct);
    }
    finally
    {
      await bus.StopAsync(CancellationToken.None);
    }
  }

  private async Task WaitForRunJobInErrorQueueAsync(Guid jobId)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    cts.CancelAfter(WaitTimeout);

    await using var connection = await CreateConnectionAsync();
    while (true)
    {
      await using var channel = await connection.CreateChannelAsync(cancellationToken: cts.Token);
      try
      {
        var delivery = await channel.BasicGetAsync(RunJobErrorQueueName, autoAck: true, cts.Token);
        if (delivery is not null)
        {
          if (ReadJobId(delivery.Body) == jobId)
          {
            return;
          }
          continue;
        }
      }
      catch (OperationInterruptedException ex) when (ex.ShutdownReason is { ReplyCode: 404 })
      {
      }

      await Task.Delay(TimeSpan.FromMilliseconds(100), cts.Token);
    }
  }

  private Task<IConnection> CreateConnectionAsync()
  {
    var rabbit = infra.CreateRabbitMqOptions();
    var factory = new ConnectionFactory
    {
      HostName = rabbit.Host,
      Port = rabbit.Port,
      VirtualHost = rabbit.VHost,
      UserName = rabbit.Username,
      Password = rabbit.Password,
    };
    return factory.CreateConnectionAsync(Ct);
  }

  private static Guid? ReadJobId(ReadOnlyMemory<byte> body) =>
    JsonNode.Parse(body.Span)?["message"]?["jobId"]?.GetValue<Guid>();

  private async Task<IHost> StartWorkerAsync(CountingProcessRunner runner, ObservedEvents events)
  {
    var rabbit = infra.CreateRabbitMqOptions();
    var builder = Host.CreateApplicationBuilder();
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
      ["RabbitMq:Host"] = rabbit.Host,
      ["RabbitMq:Port"] = rabbit.Port.ToString(CultureInfo.InvariantCulture),
      ["RabbitMq:Username"] = rabbit.Username,
      ["RabbitMq:Password"] = rabbit.Password,
    });

    builder.AddServiceDefaults();
    builder.AddMessaging(c =>
    {
      c.AddConsumer<RunJobConsumer, RunJobConsumerDefinition>();
      c.AddConsumer<WorkerEventsProbe>();
    });
    builder.Services
      .AddSingleton<IProcessRunner>(runner)
      .AddSingleton<IOutputSink, NullOutputSink>()
      .AddSingleton(new WorkerIdentity(WorkerId))
      .AddSingleton<WorkerMetrics>()
      .AddSingleton(TimeProvider.System)
      .AddSingleton(events);
    builder.Services.AddOptions<MassTransitHostOptions>().Configure(o => o.WaitUntilStarted = true);

    var host = builder.Build();
    await host.StartAsync(Ct);
    return host;
  }

  private sealed class CountingProcessRunner(bool fail) : IProcessRunner
  {
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct)
    {
      Interlocked.Increment(ref _calls);
      if (fail)
      {
        throw new InvalidOperationException("Simulated worker bug.");
      }
      return Task.FromResult(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    }
  }

  private sealed class NullOutputSink : IOutputSink
  {
    public ValueTask WriteLineAsync(OutputStream stream, string line, CancellationToken ct) => ValueTask.CompletedTask;
  }

  private sealed class ObservedEvents
  {
    private readonly ConcurrentQueue<object> _messages = new();

    public void Add(object message) => _messages.Enqueue(message);

    public IEnumerable<T> Of<T>() => _messages.OfType<T>();

    public async Task<T> WaitForAsync<T>(Func<T, bool> predicate)
    {
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      cts.CancelAfter(WaitTimeout);
      while (true)
      {
        foreach (var message in Of<T>())
        {
          if (predicate(message))
          {
            return message;
          }
        }
        await Task.Delay(TimeSpan.FromMilliseconds(50), cts.Token);
      }
    }
  }

  private sealed class WorkerEventsProbe(ObservedEvents events) : IConsumer<AttemptLost>, IConsumer<JobStarted>
  {
    public Task Consume(ConsumeContext<AttemptLost> context)
    {
      events.Add(context.Message);
      return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<JobStarted> context)
    {
      events.Add(context.Message);
      return Task.CompletedTask;
    }
  }
}
