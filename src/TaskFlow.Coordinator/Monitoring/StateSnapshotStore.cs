using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Monitoring;

internal sealed record StateSnapshot(DateTimeOffset TakenAt, double OldestQueuedAgeSeconds, long StuckRunning, long WorkersAlive);

internal sealed class StateSnapshotStore(TaskFlowDbContext dbContext)
{
  public async Task<StateSnapshot> ReadAsync(DateTimeOffset now, TimeSpan aliveWindow, TimeSpan stuckGrace, CancellationToken ct)
  {
    var aliveCutoff = now - aliveWindow;
    var row = await dbContext.Database.SqlQuery<Row>($"""
      select
        coalesce((
          select extract(epoch from {now} - min(updated_at))::double precision
          from jobs
          where current_state = {JobStatus.Queued}
        ), 0) as oldest_queued_age,
        (
          select count(*)
          from jobs j
          join job_attempts a on a.job_id = j.correlation_id and a.attempt = j.current_attempt
          where j.current_state = {JobStatus.Running}
            and a.started_at + j.timeout_seconds * interval '1 second' + {stuckGrace}
              + case when a.pause_revision > 0 then {JobLimits.PauseSecondsMax} else 0 end * interval '1 second' < {now}
        ) as stuck_running,
        (
          select count(*)
          from workers
          where last_seen_at > {aliveCutoff}
        ) as workers_alive
      """).SingleAsync(ct);

    return new StateSnapshot(now, Math.Max(0, row.OldestQueuedAge), row.StuckRunning, row.WorkersAlive);
  }

  private sealed record Row(double OldestQueuedAge, long StuckRunning, long WorkersAlive);
}
