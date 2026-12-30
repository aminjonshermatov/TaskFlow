using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Logs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.Coordinator.Logs;

internal sealed partial class LogHistoryReader(
  TaskFlowDbContext dbContext,
  IObjectStorage storage,
  ILogger<LogHistoryReader> logger)
{
  private const int LinesPerFullBatch = 64;
  private const int MaxPageReadChunk = 256;
  private static readonly TimeSpan StorageTimeout = TimeSpan.FromSeconds(15);

  public async Task<ArchivedLogPage> ReadPageAsync(Guid jobId, LogLineKey? before, int limit, CancellationToken ct)
  {
    var segments = await SegmentKeysAsync(jobId, ct);
    while (true)
    {
      var page = await ReadOnceAsync(jobId, segments, before, limit, ct);
      var current = await SegmentKeysAsync(jobId, ct);
      if (current.SequenceEqual(segments))
      {
        return page;
      }
      segments = current;
    }
  }

  private async Task<List<LogLineKey>> SegmentKeysAsync(Guid jobId, CancellationToken ct)
  {
    var keys = await dbContext.JobLogSegments
      .Where(s => s.JobId == jobId)
      .OrderByDescending(s => s.Attempt).ThenByDescending(s => s.FirstSeq)
      .Select(s => new { s.Attempt, s.FirstSeq })
      .ToListAsync(ct);
    return [.. keys.Select(k => new LogLineKey(k.Attempt, k.FirstSeq))];
  }

  private async Task<ArchivedLogPage> ReadOnceAsync(
    Guid jobId, List<LogLineKey> segmentKeys, LogLineKey? before, int limit, CancellationToken ct)
  {
    var collector = new LogPageCollector(before, limit);
    var segments = new Queue<LogLineKey>(segmentKeys.Where(key => before is not { } cursor || key.CompareTo(cursor) < 0));
    await using var rows = RowsNewestFirstAsync(jobId, segmentKeys.Count > 0, before, limit, ct).GetAsyncEnumerator(ct);
    var hasRow = await rows.MoveNextAsync();
    while (!collector.IsFull)
    {
      if (segments.TryPeek(out var segment) && (!hasRow || segment.CompareTo(rows.Current.Key) > 0))
      {
        segments.Dequeue();
        try
        {
          await AddSegmentAsync(jobId, segment, before, collector, ct);
        }
        catch (StorageUnavailableException exception) when (collector.Count > 0)
        {
          LogPageCut(exception, jobId);
          return collector.BuildPartial();
        }
      }
      else if (hasRow)
      {
        var lines = JsonSerializer.Deserialize(rows.Current.Lines, LogsJsonContext.Default.IReadOnlyListLogLine) ?? [];
        collector.AddBatchNewestFirst(rows.Current.Key.Attempt, rows.Current.Key.Seq, lines);
        hasRow = !collector.IsFull && await rows.MoveNextAsync();
      }
      else
      {
        break;
      }
    }
    return collector.Build();
  }

  private async IAsyncEnumerable<ArchivedRow> RowsNewestFirstAsync(
    Guid jobId, bool hasSegments, LogLineKey? before, int limit, [EnumeratorCancellation] CancellationToken ct)
  {
    var query = dbContext.JobLogBatches.AsNoTracking().Where(b => b.JobId == jobId);
    if (hasSegments)
    {
      query = query.Where(b => !dbContext.JobLogSegments.Any(s =>
        s.JobId == b.JobId && s.Attempt == b.Attempt && s.FirstSeq <= b.FirstSeq && b.FirstSeq + b.LineCount <= s.EndSeq));
    }

    var chunk = limit / LinesPerFullBatch + 2;
    var cursor = before;
    while (true)
    {
      var page = cursor is { } key
        ? query.Where(b => EF.Functions.LessThan(ValueTuple.Create(b.Attempt, b.FirstSeq), ValueTuple.Create(key.Attempt, key.Seq)))
        : query;
      var rows = await page
        .OrderByDescending(b => b.Attempt)
        .ThenByDescending(b => b.FirstSeq)
        .Take(chunk)
        .Select(b => new { b.Attempt, b.FirstSeq, b.Lines })
        .ToListAsync(ct);
      foreach (var row in rows)
      {
        cursor = new LogLineKey(row.Attempt, row.FirstSeq);
        yield return new ArchivedRow(cursor.Value, row.Lines);
      }
      if (rows.Count < chunk)
      {
        yield break;
      }
      chunk = Math.Min(chunk * 2, MaxPageReadChunk);
    }
  }

  private async Task AddSegmentAsync(
    Guid jobId, LogLineKey key, LogLineKey? before, LogPageCollector collector, CancellationToken ct)
  {
    var segment = await dbContext.JobLogSegments
      .AsNoTracking()
      .SingleOrDefaultAsync(s => s.JobId == jobId && s.Attempt == key.Attempt && s.FirstSeq == key.Seq, ct);
    if (segment is null)
    {
      return;
    }

    var blocks = JsonSerializer.Deserialize(segment.Blocks, LogSegmentJsonContext.Default.IReadOnlyListLogBlock) ?? [];
    var end = before is { } cursor && cursor.Attempt == key.Attempt
      ? blocks.TakeWhile(block => block.FirstSeq < cursor.Seq).Count()
      : blocks.Count;
    while (end > 0 && !collector.IsFull)
    {
      var start = end;
      var lines = 0;
      do
      {
        start--;
        lines += blocks[start].LineCount;
      }
      while (start > 0 && lines < collector.Missing);

      if (await ReadBlocksAsync(segment, blocks[start], blocks[end - 1], ct) is not { } bytes)
      {
        return;
      }
      collector.AddNewestFirst(key.Attempt, LogSegments.ReadLines(bytes));
      end = start;
    }
  }

  private async Task<byte[]?> ReadBlocksAsync(JobLogSegment segment, LogBlock first, LogBlock last, CancellationToken ct)
  {
    var objectKey = LogSegments.KeyOf(segment);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(StorageTimeout);
    try
    {
      return await storage.ReadRangeAsync(objectKey, first.Offset, checked((int)(last.Offset + last.Length - first.Offset)), timeout.Token);
    }
    catch (ObjectNotFoundException exception)
    {
      LogObjectMissing(exception, objectKey);
      return null;
    }
    catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
    {
      throw new StorageUnavailableException($"The storage did not answer within {StorageTimeout}.", exception);
    }
  }

  private readonly record struct ArchivedRow(LogLineKey Key, string Lines);

  [LoggerMessage(1, LogLevel.Warning, "The storage is unavailable; the log page of job {JobId} has only the lines read before that.")]
  private partial void LogPageCut(Exception exception, Guid jobId);

  [LoggerMessage(2, LogLevel.Error, "The log object {Key} does not exist; its lines are missing from the history.")]
  private partial void LogObjectMissing(Exception exception, string key);
}
