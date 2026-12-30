using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Workers;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Workers;

internal sealed class WorkerStore(TaskFlowDbContext dbContext)
{
  public Task UpsertAsync(WorkerHeartbeat heartbeat, DateTimeOffset seenAt, CancellationToken ct)
  {
    Guid[] runningJobIds = [.. heartbeat.RunningJobIds ?? []];
    return dbContext.Database.ExecuteSqlAsync($"""
      insert into workers (id, host, slots, running_job_ids, last_seen_at)
      values ({heartbeat.WorkerId}, {heartbeat.Host}, {heartbeat.Slots}, {runningJobIds}, {seenAt})
      on conflict (id) do update
        set host = excluded.host,
            slots = excluded.slots,
            running_job_ids = excluded.running_job_ids,
            last_seen_at = excluded.last_seen_at
      """, ct);
  }

  public Task<List<Worker>> ListSeenAfterAsync(DateTimeOffset cutoff, CancellationToken ct) =>
    dbContext.Workers
      .AsNoTracking()
      .Where(w => w.LastSeenAt > cutoff)
      .OrderBy(w => EF.Functions.Collate(w.Id, "C"))
      .ToListAsync(ct);

  public Task<int> DeleteSeenBeforeAsync(DateTimeOffset cutoff, CancellationToken ct) =>
    dbContext.Workers.Where(w => w.LastSeenAt < cutoff).ExecuteDeleteAsync(ct);
}
