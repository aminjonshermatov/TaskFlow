using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Options;

using RabbitMQ.Stream.Client;
using RabbitMQ.Stream.Client.AMQP;
using RabbitMQ.Stream.Client.Reliable;

using TaskFlow.Contracts.Logs;
using TaskFlow.ServiceDefaults.Options;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Logs;

internal sealed partial class StreamLogBatchPublisher(
  IOptions<RabbitMqOptions> rabbitMqOptions,
  WorkerIdentity worker,
  TimeProvider timeProvider,
  ILoggerFactory loggerFactory,
  ILogger<StreamLogBatchPublisher> logger) : BackgroundService, ILogBatchPublisher
{
  public const int MaxMessageBytes = 512 * 1024;

  private static readonly TimeSpan ConnectRetryDelay = TimeSpan.FromSeconds(5);

  private readonly ConcurrentDictionary<Message, Pending> _pending = new(ReferenceEqualityComparer.Instance);

  private StreamSystem? _system;
  private volatile Producer? _producer;

  public bool IsConnected => _producer is not null;

  public async ValueTask<Task<bool>> SendAsync(LogBatch batch, CancellationToken ct)
  {
    var producer = _producer;
    if (producer is null)
    {
      return Task.FromResult(false);
    }

    List<Task<bool>> confirmations = [];
    try
    {
      foreach (var (part, body, length) in Split(batch))
      {
        confirmations.Add(await SendPartAsync(producer, part, body, length, ct));
      }
    }
    catch (Exception e)
    {
      if (e is not OperationCanceledException || !ct.IsCancellationRequested)
      {
        LogSendFailed(e, batch.JobId, batch.Attempt);
      }
      confirmations.Add(Task.FromResult(false));
    }
    return confirmations.Count == 1 ? confirmations[0] : AllConfirmedAsync(confirmations);
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        await ConnectAsync();
        LogConnected(JobLogStream.StreamName);
        return;
      }
      catch (Exception e) when (e is not OperationCanceledException)
      {
        LogConnectFailed(e, JobLogStream.StreamName, ConnectRetryDelay);
        await CloseAsync();
      }

      try
      {
        await Task.Delay(ConnectRetryDelay, timeProvider, stoppingToken);
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        return;
      }
    }
  }

  public override async Task StopAsync(CancellationToken cancellationToken)
  {
    await base.StopAsync(cancellationToken);
    await CloseAsync();
  }

  private async Task ConnectAsync()
  {
    var options = rabbitMqOptions.Value;
    var endpoint = new DnsEndPoint(options.Host, options.StreamPort);
    var config = new StreamSystemConfig
    {
      UserName = options.Username,
      Password = options.Password,
      VirtualHost = options.VHost,
      Endpoints = [endpoint],
      ClientProvidedName = $"taskflow-worker@{worker.Id}",
    };
    if (options.StreamAddressResolver)
    {
      config.AddressResolver = new AddressResolver(endpoint);
    }

    _system = await StreamSystem.Create(config, loggerFactory.CreateLogger<StreamSystem>());
    _producer = await Producer.Create(
      new ProducerConfig(_system, JobLogStream.StreamName)
      {
        ClientProvidedName = $"taskflow-worker-logs@{worker.Id}",
        Filter = new ProducerFilter { FilterValue = message => (string)message.ApplicationProperties[JobLogStream.JobIdProperty] },
        ConfirmationHandler = OnConfirmation,
      },
      loggerFactory.CreateLogger<Producer>());
  }

  private async Task CloseAsync()
  {
    var producer = _producer;
    _producer = null;
    if (producer is not null)
    {
      await producer.Close();
    }

    var system = _system;
    _system = null;
    if (system is not null)
    {
      await system.Close();
    }

    foreach (var pending in _pending.Values)
    {
      pending.Confirmation.TrySetResult(false);
    }
  }

  private async ValueTask<Task<bool>> SendPartAsync(
    Producer producer, LogBatch batch, byte[] body, int length, CancellationToken ct)
  {
    var message = new Message(new Data(new ReadOnlySequence<byte>(body, 0, length)))
    {
      ApplicationProperties = new ApplicationProperties { [JobLogStream.JobIdProperty] = batch.JobId.ToString() },
    };
    var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    _pending[message] = new Pending(confirmation, body);
    try
    {
      await producer.Send(message).AsTask().WaitAsync(ct);
      return WaitForConfirmationAsync(message, confirmation, ct);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      _pending.TryRemove(message, out _);
      return Task.FromResult(false);
    }
    catch (Exception e)
    {
      _pending.TryRemove(message, out _);
      LogSendFailed(e, batch.JobId, batch.Attempt);
      return Task.FromResult(false);
    }
  }

  private async Task<bool> WaitForConfirmationAsync(
    Message message, TaskCompletionSource<bool> confirmation, CancellationToken ct)
  {
    try
    {
      await using var registration = ct.Register(() => confirmation.TrySetResult(false));
      return await confirmation.Task;
    }
    finally
    {
      _pending.TryRemove(message, out _);
    }
  }

  private static async Task<bool> AllConfirmedAsync(List<Task<bool>> confirmations) =>
    (await Task.WhenAll(confirmations)).All(confirmed => confirmed);

  private Task OnConfirmation(MessagesConfirmation confirmation)
  {
    var confirmed = confirmation.Status == ConfirmationStatus.Confirmed;
    foreach (var message in confirmation.Messages)
    {
      if (_pending.TryRemove(message, out var pending))
      {
        ArrayPool<byte>.Shared.Return(pending.Body);
        pending.Confirmation.TrySetResult(confirmed);
      }
    }
    return Task.CompletedTask;
  }

  internal static IEnumerable<(LogBatch Batch, byte[] Body, int Length)> Split(LogBatch batch)
  {
    var writer = new PooledByteBufferWriter(16 * 1024);
    try
    {
      using var json = new Utf8JsonWriter(writer);
      JsonSerializer.Serialize(json, batch, LogsJsonContext.Default.LogBatch);
    }
    catch
    {
      writer.ReturnToPool();
      throw;
    }

    if (batch.Lines.Count <= 1 || writer.WrittenCount <= MaxMessageBytes)
    {
      return [(batch, writer.Detach(), writer.WrittenCount)];
    }

    writer.ReturnToPool();
    var half = batch.Lines.Count / 2;
    var first = batch with { Lines = [.. batch.Lines.Take(half)], IsLast = false };
    var second = batch with { FirstSeq = batch.FirstSeq + half, Lines = [.. batch.Lines.Skip(half)] };
    return [.. Split(first), .. Split(second)];
  }

  private sealed record Pending(TaskCompletionSource<bool> Confirmation, byte[] Body);

  [LoggerMessage(1, LogLevel.Information, "Connected to the log stream {Stream}.")]
  private partial void LogConnected(string stream);

  [LoggerMessage(2, LogLevel.Warning, "Cannot connect to the log stream {Stream}; job output is not published until it is reachable. Next try in {Delay}.")]
  private partial void LogConnectFailed(Exception exception, string stream, TimeSpan delay);

  [LoggerMessage(3, LogLevel.Warning, "Publishing a log batch of job {JobId} attempt {Attempt} failed; the batch is lost.")]
  private partial void LogSendFailed(Exception exception, Guid jobId, int attempt);
}
