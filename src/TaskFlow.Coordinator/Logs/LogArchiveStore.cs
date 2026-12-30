using Microsoft.EntityFrameworkCore;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Logs;

internal sealed class LogArchiveStore(TaskFlowDbContext dbContext)
{
  public Task<int> InsertAsync(IReadOnlyList<JobLogBatch> rows, CancellationToken ct)
  {
    var jobIds = rows.Select(r => r.JobId).ToArray();
    var attempts = rows.Select(r => r.Attempt).ToArray();
    var firstSeqs = rows.Select(r => r.FirstSeq).ToArray();
    var lineCounts = rows.Select(r => r.LineCount).ToArray();
    var isLasts = rows.Select(r => r.IsLast).ToArray();
    var lines = rows.Select(r => r.Lines).ToArray();
    var offsets = rows.Select(r => r.StreamOffset).ToArray();
    var archivedAts = rows.Select(r => r.ArchivedAt).ToArray();

    return dbContext.Database.ExecuteSqlAsync($"""
      insert into job_log_batches (job_id, attempt, first_seq, line_count, is_last, lines, stream_offset, archived_at)
      select * from unnest({jobIds}, {attempts}, {firstSeqs}, {lineCounts}, {isLasts}, {lines}::jsonb[], {offsets}, {archivedAts})
      on conflict (job_id, attempt, first_seq) do nothing
      """, ct);
  }

  public Task<bool> JobExistsAsync(Guid jobId, CancellationToken ct) =>
    dbContext.Jobs.AsNoTracking().AnyAsync(j => j.CorrelationId == jobId, ct);

  public async Task<ArchiveTail> ReadTailAsync(Guid jobId, int currentAttempt, CancellationToken ct)
  {
    var batches = dbContext.JobLogBatches.AsNoTracking().Where(b => b.JobId == jobId);
    var newestOffset = await batches
      .OrderByDescending(b => b.Attempt)
      .ThenByDescending(b => b.FirstSeq)
      .Select(b => (long?)b.StreamOffset)
      .FirstOrDefaultAsync(ct);
    var currentAttemptFinished = await batches
      .Where(b => b.Attempt == currentAttempt)
      .OrderByDescending(b => b.FirstSeq)
      .Select(b => b.IsLast)
      .FirstOrDefaultAsync(ct);
    var segments = dbContext.JobLogSegments.Where(s => s.JobId == jobId);
    var newestMovedOffset = await segments
      .OrderByDescending(s => s.Attempt)
      .ThenByDescending(s => s.FirstSeq)
      .Select(s => (long?)s.StreamOffset)
      .FirstOrDefaultAsync(ct);
    currentAttemptFinished |= await segments.AnyAsync(s => s.Attempt == currentAttempt && s.IsLast, ct);
    return new ArchiveTail(newestOffset > newestMovedOffset ? newestOffset : newestMovedOffset ?? newestOffset, currentAttemptFinished);
  }

  public Task<int> DeleteArchivedBeforeAsync(DateTimeOffset cutoff, int chunk, CancellationToken ct) =>
    dbContext.Database.ExecuteSqlAsync($"""
      delete from job_log_batches
      where ctid in (select ctid from job_log_batches where archived_at < {cutoff} limit {chunk})
      """, ct);
}

internal sealed record ArchiveTail(long? NewestStreamOffset, bool CurrentAttemptFinished);
