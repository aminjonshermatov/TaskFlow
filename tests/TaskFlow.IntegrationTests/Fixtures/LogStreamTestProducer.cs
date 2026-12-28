using System.Buffers;
using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RabbitMQ.Stream.Client;
using RabbitMQ.Stream.Client.AMQP;
using RabbitMQ.Stream.Client.Reliable;

using TaskFlow.Contracts.Logs;

namespace TaskFlow.IntegrationTests.Fixtures;

internal static class LogStreamTestProducer
{
  private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(30);

  public static Task PublishAsync(InfraFixture infra, IEnumerable<LogBatch> batches, CancellationToken ct) =>
    PublishAsync(infra, InfraFixture.RootVHost, batches, ct);

  public static Task PublishAsync(InfraFixture infra, string vhost, IEnumerable<LogBatch> batches, CancellationToken ct) =>
    PublishRawAsync(infra, vhost, batches.Select(b => (b.JobId.ToString(), JsonSerializer.SerializeToUtf8Bytes(b, LogsJsonContext.Default.LogBatch))), ct);

  public static Task PublishRawAsync(InfraFixture infra, IEnumerable<(string JobId, byte[] Body)> messages, CancellationToken ct) =>
    PublishRawAsync(infra, InfraFixture.RootVHost, messages, ct);

  public static async Task PublishRawAsync(
    InfraFixture infra, string vhost, IEnumerable<(string JobId, byte[] Body)> messages, CancellationToken ct)
  {
    var rabbit = infra.CreateRabbitMqOptions(vhost);
    var endpoint = new DnsEndPoint(rabbit.Host, rabbit.StreamPort);
    await using var system = await StreamSystem.Create(new StreamSystemConfig
    {
      UserName = rabbit.Username,
      Password = rabbit.Password,
      VirtualHost = rabbit.VHost,
      Endpoints = [endpoint],
      AddressResolver = new AddressResolver(endpoint),
    }, NullLogger<StreamSystem>.Instance);

    var items = messages.ToList();
    var confirmed = 0;
    var allConfirmed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var producer = await Producer.Create(new ProducerConfig(system, JobLogStream.StreamName)
    {
      Filter = new ProducerFilter { FilterValue = m => (string)m.ApplicationProperties[JobLogStream.JobIdProperty] },
      ConfirmationHandler = confirmation =>
      {
        if (confirmation.Status != ConfirmationStatus.Confirmed)
        {
          allConfirmed.TrySetException(new InvalidOperationException($"Batch not confirmed: {confirmation.Status}."));
        }
        else if (Interlocked.Add(ref confirmed, confirmation.Messages.Count) >= items.Count)
        {
          allConfirmed.TrySetResult();
        }
        return Task.CompletedTask;
      },
    }, NullLogger<Producer>.Instance);
    try
    {
      foreach (var (jobId, body) in items)
      {
        await producer.Send(new Message(body)
        {
          ApplicationProperties = new ApplicationProperties { [JobLogStream.JobIdProperty] = jobId },
        });
      }

      if (items.Count > 0)
      {
        await allConfirmed.Task.WaitAsync(ConfirmTimeout, ct);
      }
    }
    finally
    {
      await producer.Close();
    }
  }

  public static Task<List<(ulong Offset, LogBatch Batch)>> ReadAsync(
    InfraFixture infra, Guid jobId, int count, CancellationToken ct) =>
    ReadAsync(infra, InfraFixture.RootVHost, jobId, count, ct);

  public static async Task<List<(ulong Offset, LogBatch Batch)>> ReadAsync(
    InfraFixture infra, string vhost, Guid jobId, int count, CancellationToken ct)
  {
    var rabbit = infra.CreateRabbitMqOptions(vhost);
    var endpoint = new DnsEndPoint(rabbit.Host, rabbit.StreamPort);
    await using var system = await StreamSystem.Create(new StreamSystemConfig
    {
      UserName = rabbit.Username,
      Password = rabbit.Password,
      VirtualHost = rabbit.VHost,
      Endpoints = [endpoint],
      AddressResolver = new AddressResolver(endpoint),
    }, NullLogger<StreamSystem>.Instance);

    var found = new List<(ulong, LogBatch)>();
    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var consumer = await Consumer.Create(new ConsumerConfig(system, JobLogStream.StreamName)
    {
      OffsetSpec = new OffsetTypeFirst(),
      MessageHandler = (_, _, context, message) =>
      {
        var batch = JsonSerializer.Deserialize(message.Data.Contents.ToArray(), LogsJsonContext.Default.LogBatch);
        if (batch?.JobId == jobId)
        {
          lock (found)
          {
            found.Add((context.Offset, batch));
            if (found.Count >= count)
            {
              done.TrySetResult();
            }
          }
        }
        return Task.CompletedTask;
      },
    }, NullLogger<Consumer>.Instance);
    try
    {
      await done.Task.WaitAsync(ConfirmTimeout, ct);
      lock (found)
      {
        return [.. found.OrderBy(f => f.Item1)];
      }
    }
    finally
    {
      await consumer.Close();
    }
  }
}
