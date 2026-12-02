using System.Globalization;

using MassTransit;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Dispatching;

internal sealed class DueJobDispatcher(
  TaskFlowDbContext dbContext,
  IPublishEndpoint publishEndpoint,
  TimeProvider timeProvider) : IDueJobDispatcher
{
  public async Task<int> DispatchDueAsync(TimeSpan idleInTransactionSessionTimeout, int batchSize, CancellationToken ct)
  {
    var now = timeProvider.GetUtcNow();
    await using var tx = await dbContext.Database.BeginTransactionAsync(ct);

    var timeout = Convert.ToInt64(idleInTransactionSessionTimeout.TotalMilliseconds)
      .ToString(CultureInfo.InvariantCulture);
    await dbContext.Database.ExecuteSqlAsync(
      $"select set_config('idle_in_transaction_session_timeout', {timeout}, true)", ct);

    var jobIds = await dbContext.Database.SqlQuery<Guid>($"""
      select correlation_id as "Value"
      from jobs
      where due_at <= {now}
      order by due_at
      for update skip locked
      limit {batchSize}
    """).ToListAsync(ct);

    if (jobIds.Count == 0)
    {
      return 0;
    }

    foreach (var jobId in jobIds)
    {
      await publishEndpoint.Publish(new JobDue(jobId), ct);
    }
    await dbContext.Jobs
      .Where(job => jobIds.Contains(job.CorrelationId))
      .ExecuteUpdateAsync(s => s.SetProperty(j => j.DueAt, (DateTimeOffset?)null), ct);
    await dbContext.SaveChangesAsync(ct);
    await tx.CommitAsync(ct);
    return jobIds.Count;
  }
}
