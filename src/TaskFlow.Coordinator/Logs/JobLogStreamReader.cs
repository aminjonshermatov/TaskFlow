using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;

using Microsoft.Extensions.Options;

using RabbitMQ.Stream.Client;
using RabbitMQ.Stream.Client.Reliable;

using TaskFlow.Contracts.Logs;

namespace TaskFlow.Coordinator.Logs;

internal sealed class JobLogStreamReader(
  LogStreamConnection connection,
  IOptions<LogStreamOptions> streamOptions,
  ILoggerFactory loggerFactory)
{
  private int _active;
  private long _opened;

  public int ActiveConsumers => Volatile.Read(ref _active);

  public long OpenedConsumers => Interlocked.Read(ref _opened);

  public async IAsyncEnumerable<LogBatch> ReadAsync(
    Guid jobId, IOffsetType start, [EnumeratorCancellation] CancellationToken ct)
  {
    var system = await connection.GetSystemAsync(ct);
    var channel = Channel.CreateBounded<LogBatch>(new BoundedChannelOptions(streamOptions.Value.ConnectionBuffer)
    {
      FullMode = BoundedChannelFullMode.Wait,
      SingleReader = true,
      SingleWriter = true,
    });
    var jobIdValue = jobId.ToString();

    var consumer = await Consumer.Create(
      new ConsumerConfig(system, JobLogStream.StreamName)
      {
        OffsetSpec = start,
        ClientProvidedName = $"taskflow-log-sse@{Environment.MachineName}",
        Filter = new ConsumerFilter
        {
          Values = [jobIdValue],
          MatchUnfiltered = false,
          PostFilter = message => IsFor(message, jobIdValue),
        },
        MessageHandler = async (_, _, _, message) =>
        {
          if (Parse(message) is { } batch && batch.JobId == jobId)
          {
            try
            {
              await channel.Writer.WriteAsync(batch, ct);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ChannelClosedException)
            {
            }
          }
        },
      },
      loggerFactory.CreateLogger<Consumer>());

    Interlocked.Increment(ref _opened);
    Interlocked.Increment(ref _active);
    try
    {
      await foreach (var batch in channel.Reader.ReadAllAsync(ct))
      {
        yield return batch;
      }
    }
    finally
    {
      Interlocked.Decrement(ref _active);
      channel.Writer.TryComplete();
      await consumer.Close();
    }
  }

  private static bool IsFor(Message message, string jobId) =>
    message.ApplicationProperties is { } properties
    && properties.TryGetValue(JobLogStream.JobIdProperty, out var value)
    && value is string id
    && id == jobId;

  private static LogBatch? Parse(Message message)
  {
    try
    {
      var reader = new Utf8JsonReader(message.Data.Contents);
      var batch = JsonSerializer.Deserialize(ref reader, LogsJsonContext.Default.LogBatch);
      return batch?.Lines is null ? null : batch;
    }
    catch (JsonException)
    {
      return null;
    }
  }
}
