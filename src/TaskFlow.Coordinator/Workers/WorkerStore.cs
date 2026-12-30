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
    var limits = heartbeat.Limits;
    return dbContext.Database.ExecuteSqlAsync($"""
      insert into workers (id, host, slots, running_job_ids, last_seen_at,
        default_memory_mib, max_memory_mib, default_cpu_millis, max_cpu_millis)
      values ({heartbeat.WorkerId}, {heartbeat.Host}, {heartbeat.Slots}, {runningJobIds}, {seenAt},
        {limits?.DefaultMemoryMiB}, {limits?.MaxMemoryMiB}, {limits?.DefaultCpuMillis}, {limits?.MaxCpuMillis})
      on conflict (id) do update
        set host = excluded.host,
            slots = excluded.slots,
            running_job_ids = excluded.running_job_ids,
            last_seen_at = excluded.last_seen_at,
            default_memory_mib = excluded.default_memory_mib,
            max_memory_mib = excluded.max_memory_mib,
            default_cpu_millis = excluded.default_cpu_millis,
            max_cpu_millis = excluded.max_cpu_millis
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
