using System.Diagnostics;
using System.Globalization;

using MassTransit;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Tracing;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Dispatching;

internal sealed class DueJobDispatcher(
  TaskFlowDbContext dbContext,
  IPublishEndpoint publishEndpoint,
  JobMetrics metrics,
  TimeProvider timeProvider) : IDueJobDispatcher
{
  internal const string TickActivityName = "dispatch due jobs";
  internal const string JobActivityName = "dispatch job";
  internal const string BatchSizeTag = "taskflow.dispatch.batch_size";

  public async Task<int> DispatchDueAsync(TimeSpan idleInTransactionSessionTimeout, int batchSize, CancellationToken ct)
  {
    var now = timeProvider.GetUtcNow();
    await using var tx = await dbContext.Database.BeginTransactionAsync(ct);

    var timeout = Convert.ToInt64(idleInTransactionSessionTimeout.TotalMilliseconds)
      .ToString(CultureInfo.InvariantCulture);
    await dbContext.Database.ExecuteSqlAsync(
      $"select set_config('idle_in_transaction_session_timeout', {timeout}, true)", ct);

    var dueJobs = await dbContext.Database.SqlQuery<DueJob>($"""
      select correlation_id as job_id, trace_parent
      from jobs
      where due_at <= {now}
      order by priority desc, due_at
      for update skip locked
      limit {batchSize}
    """).ToListAsync(ct);

    if (dueJobs.Count == 0)
    {
      return 0;
    }

    using var tick = CoordinatorActivitySource.Instance.StartActivity(TickActivityName);
    tick?.SetTag(BatchSizeTag, dueJobs.Count);

    foreach (var job in dueJobs)
    {
      await PublishJobDueAsync(job, tick, ct);
    }

    var jobIds = dueJobs.Select(job => job.JobId).ToList();
    await dbContext.Jobs
      .Where(job => jobIds.Contains(job.CorrelationId))
      .ExecuteUpdateAsync(s => s.SetProperty(j => j.DueAt, (DateTimeOffset?)null), ct);
    await dbContext.SaveChangesAsync(ct);
    await tx.CommitAsync(ct);
    metrics.Dispatched(dueJobs.Count);
    return dueJobs.Count;
  }

  private async Task PublishJobDueAsync(DueJob job, Activity? tick, CancellationToken ct)
  {
    List<ActivityLink> links = [];
    if (W3CTraceParent.TryParse(job.TraceParent, out var submitContext))
    {
      links.Add(new ActivityLink(submitContext));
    }
    if (tick is not null)
    {
      links.Add(new ActivityLink(tick.Context));
    }

    Activity.Current = null;
    using var activity = CoordinatorActivitySource.Instance.StartActivity(
      ActivityKind.Internal, parentContext: default, links: links, name: JobActivityName);
    activity?.SetTag(OtelConstants.JobIdTag, job.JobId.ToString());

    await publishEndpoint.Publish(new JobDue(job.JobId), ct);
  }

  private sealed record DueJob(Guid JobId, string? TraceParent);
}
