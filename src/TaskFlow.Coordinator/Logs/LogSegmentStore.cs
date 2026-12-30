using System.Data;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Logs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.Coordinator.Logs;

internal readonly record struct LogAttempt(Guid JobId, int Attempt);

internal sealed class LogSegmentStore(TaskFlowDbContext dbContext, IObjectStorage storage)
{
  public async Task<IReadOnlyList<LogAttempt>> FindMovableAsync(DateTimeOffset cutoff, CancellationToken ct)
  {
    var attempts = await dbContext.JobLogBatches
      .Where(b => b.ArchivedAt < cutoff)
      .Select(b => new { b.JobId, b.Attempt })
      .Distinct()
      .Where(a => !dbContext.JobLogBatches.Any(b => b.JobId == a.JobId && b.Attempt == a.Attempt && b.ArchivedAt >= cutoff))
      .OrderBy(a => a.JobId).ThenBy(a => a.Attempt)
      .ToListAsync(ct);
    return [.. attempts.Select(a => new LogAttempt(a.JobId, a.Attempt))];
  }

  public async Task<bool> MoveAsync(LogAttempt attempt, DateTimeOffset cutoff, CancellationToken ct)
  {
    await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
    if (!await TryLockAsync(attempt, ct))
    {
      return false;
    }

    await DeleteAlreadyMovedAsync(attempt, ct);
    var moved = await StoreAsync(attempt, cutoff, ct);
    await transaction.CommitAsync(ct);
    return moved;
  }

  public Task<List<JobLogSegment>> FindExpiredAsync(DateTimeOffset cutoff, int limit, CancellationToken ct) =>
    dbContext.JobLogSegments
      .AsNoTracking()
      .Where(s => s.ArchivedAt < cutoff)
      .OrderBy(s => s.ArchivedAt)
      .Take(limit)
      .ToListAsync(ct);

  public async Task DeleteAsync(JobLogSegment segment, CancellationToken ct)
  {
    if (segment.Size > 0)
    {
      await storage.DeleteAsync(LogSegments.KeyOf(segment), ct);
    }
    await dbContext.JobLogSegments
      .Where(s => s.JobId == segment.JobId && s.Attempt == segment.Attempt && s.FirstSeq == segment.FirstSeq)
      .ExecuteDeleteAsync(ct);
  }

  private async Task<bool> TryLockAsync(LogAttempt attempt, CancellationToken ct)
  {
    var key = $"job-log:{attempt.JobId}:{attempt.Attempt}";
    var locked = await dbContext.Database
      .SqlQuery<bool>($"""select pg_try_advisory_xact_lock(hashtextextended({key}, 0)) as "Value" """)
      .ToListAsync(ct);
    return locked[0];
  }

  private Task<int> DeleteAlreadyMovedAsync(LogAttempt attempt, CancellationToken ct) =>
    dbContext.JobLogBatches
      .Where(b => b.JobId == attempt.JobId && b.Attempt == attempt.Attempt)
      .Where(b => dbContext.JobLogSegments.Any(s =>
        s.JobId == b.JobId && s.Attempt == b.Attempt
        && s.FirstSeq <= b.FirstSeq && b.FirstSeq + b.LineCount <= s.EndSeq
        && (b.LineCount > 0 || s.IsLast)))
      .ExecuteDeleteAsync(ct);

  private async Task<bool> StoreAsync(LogAttempt attempt, DateTimeOffset cutoff, CancellationToken ct)
  {
    var batches = dbContext.JobLogBatches
      .AsNoTracking()
      .Where(b => b.JobId == attempt.JobId && b.Attempt == attempt.Attempt && b.ArchivedAt < cutoff);

    using var writer = new LogSegmentWriter();
    JobLogSegment? segment = null;
    await foreach (var batch in batches.OrderBy(b => b.FirstSeq).AsAsyncEnumerable().WithCancellation(ct))
    {
      writer.Add(batch.FirstSeq, JsonSerializer.Deserialize(batch.Lines, LogsJsonContext.Default.IReadOnlyListLogLine) ?? []);
      segment ??= new JobLogSegment { JobId = batch.JobId, Attempt = batch.Attempt, FirstSeq = batch.FirstSeq };
      segment.EndSeq = batch.FirstSeq + batch.LineCount;
      segment.IsLast |= batch.IsLast;
      segment.StreamOffset = Math.Max(segment.StreamOffset, batch.StreamOffset);
      segment.ArchivedAt = batch.ArchivedAt > segment.ArchivedAt ? batch.ArchivedAt : segment.ArchivedAt;
    }
    if (segment is null)
    {
      return false;
    }

    var content = writer.Complete();
    segment.Size = content.Length;
    segment.Blocks = JsonSerializer.Serialize(writer.Blocks, LogSegmentJsonContext.Default.IReadOnlyListLogBlock);
    if (content.Length > 0)
    {
      await storage.PutAsync(LogSegments.KeyOf(segment), content, content.Length, ct);
    }
    dbContext.JobLogSegments.Add(segment);
    await dbContext.SaveChangesAsync(ct);
    await batches.ExecuteDeleteAsync(ct);
    return true;
  }
}
