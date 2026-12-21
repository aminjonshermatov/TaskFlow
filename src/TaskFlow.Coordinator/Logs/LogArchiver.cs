using System.Buffers;
using System.Text.Json;
using System.Threading.Channels;

using Microsoft.Extensions.Options;

using Npgsql;

using RabbitMQ.Stream.Client;
using RabbitMQ.Stream.Client.Reliable;

using TaskFlow.Contracts.Logs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Logs;

internal sealed partial class LogArchiver(
  LogStreamConnection connection,
  IServiceScopeFactory scopeFactory,
  IOptions<LogArchiveOptions> archiveOptions,
  LogArchiveMetrics metrics,
  TimeProvider timeProvider,
  ILoggerFactory loggerFactory,
  ILogger<LogArchiver> logger) : BackgroundService
{
  private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
  private static readonly TimeSpan MaxInsertBackoff = TimeSpan.FromSeconds(30);

  private readonly LogArchiveOptions _options = archiveOptions.Value;

  private readonly record struct Received(ulong Offset, DateTimeOffset StoredAt, byte[] Body);

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (!_options.Enabled)
    {
      return;
    }

    while (true)
    {
      try
      {
        await RunAsync(stoppingToken);
        return;
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        return;
      }
      catch (Exception e)
      {
        LogArchiverFailed(e, RetryDelay);
      }

      try
      {
        await Task.Delay(RetryDelay, timeProvider, stoppingToken);
      }
      catch (OperationCanceledException)
      {
        return;
      }
    }
  }

  private async Task RunAsync(CancellationToken stoppingToken)
  {
    var channel = Channel.CreateBounded<Received>(new BoundedChannelOptions(_options.BufferCapacity)
    {
      FullMode = BoundedChannelFullMode.Wait,
      SingleReader = true,
      SingleWriter = true,
    });

    Consumer? consumer = null;
    try
    {
      var system = await connection.GetSystemAsync(stoppingToken);
      consumer = await SubscribeAsync(system, channel.Writer, stoppingToken);
      await ArchiveLoopAsync(system, channel.Reader, stoppingToken);
    }
    finally
    {
      if (consumer is not null)
      {
        try
        {
          await consumer.Close();
        }
        catch (Exception e)
        {
          LogCloseFailed(e);
        }
      }
    }
  }

  private async Task<Consumer> SubscribeAsync(StreamSystem system, ChannelWriter<Received> writer, CancellationToken ct)
  {
    while (true)
    {
      try
      {
        var consumer = await Consumer.Create(
          new ConsumerConfig(system, JobLogStream.StreamName)
          {
            Reference = _options.ConsumerName,
            IsSingleActiveConsumer = true,
            ClientProvidedName = $"{_options.ConsumerName}@{Environment.MachineName}",
            OffsetSpec = new OffsetTypeFirst(),
            ConsumerUpdateListener = (reference, stream, isActive) => StartOffsetAsync(system, reference, stream, isActive),
            MessageHandler = async (_, _, context, message) =>
            {
              var storedAt = DateTimeOffset.UnixEpoch + context.Timestamp;
              await writer.WriteAsync(new Received(context.Offset, storedAt, message.Data.Contents.ToArray()), ct);
            },
          },
          loggerFactory.CreateLogger<Consumer>());
        LogSubscribed(_options.ConsumerName);
        return consumer;
      }
      catch (Exception e) when (e is not OperationCanceledException)
      {
        LogSubscribeFailed(e, JobLogStream.StreamName, RetryDelay);
      }

      await Task.Delay(RetryDelay, timeProvider, ct);
    }
  }

  private async Task<IOffsetType> StartOffsetAsync(StreamSystem system, string reference, string stream, bool isActive)
  {
    if (!isActive)
    {
      LogBecamePassive(reference);
      return new OffsetTypeNext();
    }

    try
    {
      var stored = await system.TryQueryOffset(reference, stream);
      LogBecameActive(reference, stored);
      return stored is { } offset ? new OffsetTypeOffset(offset + 1) : new OffsetTypeFirst();
    }
    catch (Exception e)
    {
      LogQueryOffsetFailed(e, reference);
      return new OffsetTypeFirst();
    }
  }

  private async Task ArchiveLoopAsync(StreamSystem system, ChannelReader<Received> reader, CancellationToken ct)
  {
    while (await reader.WaitToReadAsync(ct))
    {
      var group = new List<Received>(_options.MaxBatchesPerInsert);
      Drain(reader, group);
      if (group.Count < _options.MaxBatchesPerInsert)
      {
        await FillUntilFlushAsync(reader, group, ct);
      }

      await PersistAsync(system, group, reader, ct);
    }
  }

  private async Task FillUntilFlushAsync(ChannelReader<Received> reader, List<Received> group, CancellationToken ct)
  {
    using var flush = new CancellationTokenSource(_options.FlushInterval, timeProvider);
    using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct, flush.Token);
    while (group.Count < _options.MaxBatchesPerInsert)
    {
      try
      {
        if (!await reader.WaitToReadAsync(wait.Token))
        {
          return;
        }
      }
      catch (OperationCanceledException) when (flush.IsCancellationRequested && !ct.IsCancellationRequested)
      {
        return;
      }

      Drain(reader, group);
    }
  }

  private void Drain(ChannelReader<Received> reader, List<Received> group)
  {
    while (group.Count < _options.MaxBatchesPerInsert && reader.TryRead(out var item))
    {
      group.Add(item);
    }
  }

  private async Task PersistAsync(StreamSystem system, List<Received> group, ChannelReader<Received> pending, CancellationToken ct)
  {
    var archivedAt = timeProvider.GetUtcNow();
    var rows = new List<JobLogBatch>(group.Count);
    foreach (var item in group)
    {
      if (ToRow(item, archivedAt) is { } row)
      {
        rows.Add(row);
      }
    }

    if (rows.Count > 0)
    {
      await InsertWithRetryAsync(rows, ct);
    }

    var last = group[^1];
    try
    {
      await system.StoreOffset(_options.ConsumerName, JobLogStream.StreamName, last.Offset);
    }
    catch (Exception e)
    {
      LogStoreOffsetFailed(e, last.Offset);
    }

    var lag = pending.TryPeek(out var oldestPending) ? timeProvider.GetUtcNow() - oldestPending.StoredAt : TimeSpan.Zero;
    metrics.Archived(group.Count, lag);
  }

  private JobLogBatch? ToRow(Received item, DateTimeOffset archivedAt)
  {
    LogBatch? batch;
    try
    {
      batch = JsonSerializer.Deserialize(item.Body, LogsJsonContext.Default.LogBatch);
    }
    catch (JsonException e)
    {
      LogMalformed(e, item.Offset);
      return null;
    }

    if (batch?.Lines is null)
    {
      LogMalformed(null, item.Offset);
      return null;
    }

    return new JobLogBatch
    {
      JobId = batch.JobId,
      Attempt = batch.Attempt,
      FirstSeq = batch.FirstSeq,
      LineCount = batch.Lines.Count,
      IsLast = batch.IsLast,
      Lines = JsonSerializer.Serialize(batch.Lines, LogsJsonContext.Default.IReadOnlyListLogLine),
      StreamOffset = checked((long)item.Offset),
      ArchivedAt = archivedAt,
    };
  }

  private async Task InsertWithRetryAsync(List<JobLogBatch> rows, CancellationToken ct)
  {
    if (await TryInsertAsync(rows, ct))
    {
      return;
    }

    foreach (var row in rows)
    {
      if (!await TryInsertAsync([row], ct))
      {
        LogRejected(row.JobId, row.Attempt, row.FirstSeq);
      }
    }
  }

  private async Task<bool> TryInsertAsync(List<JobLogBatch> rows, CancellationToken ct)
  {
    var backoff = TimeSpan.FromSeconds(1);
    while (true)
    {
      try
      {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LogArchiveStore>().InsertAsync(rows, ct);
        return true;
      }
      catch (Exception e) when (IsDataError(e))
      {
        LogDataError(e, rows.Count);
        return false;
      }
      catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
      {
        LogInsertFailed(e, rows.Count, backoff);
      }

      await Task.Delay(backoff, timeProvider, ct);
      backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxInsertBackoff.Ticks));
    }
  }

  private static bool IsDataError(Exception exception)
  {
    for (var e = exception; e is not null; e = e.InnerException)
    {
      if (e is PostgresException postgres)
      {
        return postgres.SqlState.StartsWith("22", StringComparison.Ordinal);
      }
    }
    return false;
  }

  [LoggerMessage(1, LogLevel.Information, "Log archiver subscribed to the log stream as {Reference}.")]
  private partial void LogSubscribed(string reference);

  [LoggerMessage(2, LogLevel.Warning, "Log archiver cannot subscribe to {Stream}; next try in {Delay}.")]
  private partial void LogSubscribeFailed(Exception exception, string stream, TimeSpan delay);

  [LoggerMessage(3, LogLevel.Information, "Log archiver {Reference} is active; stored offset {StoredOffset}.")]
  private partial void LogBecameActive(string reference, ulong? storedOffset);

  [LoggerMessage(4, LogLevel.Information, "Log archiver {Reference} is passive: another coordinator archives.")]
  private partial void LogBecamePassive(string reference);

  [LoggerMessage(5, LogLevel.Warning, "Log archiver {Reference} could not read its stored offset; starting from the beginning of the stream.")]
  private partial void LogQueryOffsetFailed(Exception exception, string reference);

  [LoggerMessage(6, LogLevel.Warning, "Stream message at offset {Offset} is not a log batch; skipped.")]
  private partial void LogMalformed(Exception? exception, ulong offset);

  [LoggerMessage(7, LogLevel.Warning, "Inserting {Count} log batches into the archive failed; retrying in {Delay}.")]
  private partial void LogInsertFailed(Exception exception, int count, TimeSpan delay);

  [LoggerMessage(9, LogLevel.Warning, "Postgres rejected the data of {Count} log batches; inserting them one by one to skip the rejected ones.")]
  private partial void LogDataError(Exception exception, int count);

  [LoggerMessage(10, LogLevel.Warning, "Log batch of job {JobId} attempt {Attempt} from line {FirstSeq} was rejected by Postgres and is not archived.")]
  private partial void LogRejected(Guid jobId, int attempt, long firstSeq);

  [LoggerMessage(11, LogLevel.Error, "Log archiver failed unexpectedly; restarting it in {Delay}. The API and the rest of the coordinator keep running.")]
  private partial void LogArchiverFailed(Exception exception, TimeSpan delay);

  [LoggerMessage(12, LogLevel.Warning, "Closing the log archiver consumer failed.")]
  private partial void LogCloseFailed(Exception exception);

  [LoggerMessage(8, LogLevel.Warning, "Storing the archiver offset {Offset} failed; batches after the last stored offset are archived again after a restart.")]
  private partial void LogStoreOffsetFailed(Exception exception, ulong offset);
}
