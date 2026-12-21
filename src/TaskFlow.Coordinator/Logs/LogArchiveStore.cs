using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Logs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Logs;

internal sealed class LogArchiveStore(TaskFlowDbContext dbContext)
{
  private const int LinesPerFullBatch = 64;
  private const int MaxPageReadChunk = 256;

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

  public async Task<ArchivedLogPage> ReadPageAsync(Guid jobId, LogLineKey? before, int limit, CancellationToken ct)
  {
    var collector = new LogPageCollector(before, limit);
    var query = dbContext.JobLogBatches.AsNoTracking().Where(b => b.JobId == jobId);
    if (before is { } cursor)
    {
      query = query.Where(b =>
        EF.Functions.LessThan(ValueTuple.Create(b.Attempt, b.FirstSeq), ValueTuple.Create(cursor.Attempt, cursor.Seq)));
    }

    var chunk = limit / LinesPerFullBatch + 2;
    while (!collector.IsFull)
    {
      var rows = await query
        .OrderByDescending(b => b.Attempt)
        .ThenByDescending(b => b.FirstSeq)
        .Take(chunk)
        .Select(b => new { b.Attempt, b.FirstSeq, b.Lines })
        .ToListAsync(ct);

      foreach (var row in rows)
      {
        var lines = JsonSerializer.Deserialize(row.Lines, LogsJsonContext.Default.IReadOnlyListLogLine) ?? [];
        collector.AddBatchNewestFirst(row.Attempt, row.FirstSeq, lines);
        if (collector.IsFull)
        {
          break;
        }
      }

      if (rows.Count < chunk)
      {
        break;
      }

      chunk = Math.Min(chunk * 2, MaxPageReadChunk);

      var last = rows[^1];
      query = query.Where(b =>
        EF.Functions.LessThan(ValueTuple.Create(b.Attempt, b.FirstSeq), ValueTuple.Create(last.Attempt, last.FirstSeq)));
    }

    return collector.Build();
  }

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
    return new ArchiveTail(newestOffset, currentAttemptFinished);
  }

  public Task<int> DeleteArchivedBeforeAsync(DateTimeOffset cutoff, int chunk, CancellationToken ct) =>
    dbContext.Database.ExecuteSqlAsync($"""
      delete from job_log_batches
      where ctid in (select ctid from job_log_batches where archived_at < {cutoff} limit {chunk})
      """, ct);
}

internal sealed record ArchiveTail(long? NewestStreamOffset, bool CurrentAttemptFinished);
