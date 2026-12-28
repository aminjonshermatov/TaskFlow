using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.Coordinator.Resources;

internal sealed partial class ResourceCleanup(
  IServiceScopeFactory scopeFactory,
  IObjectStorage storage,
  IOptions<ResourceOptions> options,
  TimeProvider timeProvider,
  ILogger<ResourceCleanup> logger) : BackgroundService
{
  private readonly ResourceOptions _options = options.Value;

  public async Task<int> CleanupOnceAsync(CancellationToken ct)
  {
    var total = 0;
    IReadOnlyList<Guid> deleted;
    do
    {
      deleted = await DeleteExpiredRowsAsync(ct);
      foreach (var resourceId in deleted)
      {
        try
        {
          await storage.DeleteAsync(ResourceObjects.KeyOf(resourceId), ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
          LogObjectNotDeleted(exception, resourceId);
        }
      }
      total += deleted.Count;
    }
    while (deleted.Count == _options.CleanupChunk);

    return total;
  }

  private async Task<IReadOnlyList<Guid>> DeleteExpiredRowsAsync(CancellationToken ct)
  {
    await using var scope = scopeFactory.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var now = timeProvider.GetUtcNow();
    return await dbContext.Database.SqlQuery<Guid>($"""
      delete from resources
      where id in (
        select id from resources r
        where expires_at < {now}
          and not exists (
            select 1 from job_inputs i join jobs j on j.correlation_id = i.job_id
            where i.resource_id = r.id and j.current_state = any({ResourceObjects.NotStartedJobStatuses}))
        order by expires_at
        limit {_options.CleanupChunk}
        for update skip locked)
      returning id as "Value"
      """).ToListAsync(ct);
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (!_options.CleanupEnabled)
    {
      return;
    }

    using var timer = new PeriodicTimer(_options.CleanupInterval, timeProvider);
    try
    {
      do
      {
        try
        {
          var deleted = await CleanupOnceAsync(stoppingToken);
          if (deleted > 0)
          {
            LogCleaned(deleted);
          }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
          LogCleanupFailed(exception);
        }
      }
      while (await timer.WaitForNextTickAsync(stoppingToken));
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Deleted {Count} expired resources.")]
  private partial void LogCleaned(int count);

  [LoggerMessage(2, LogLevel.Warning, "Cleaning up expired resources failed; next try at the next interval.")]
  private partial void LogCleanupFailed(Exception exception);

  [LoggerMessage(3, LogLevel.Warning, "The object of expired resource {ResourceId} was not removed from the storage; it stays as an orphan.")]
  private partial void LogObjectNotDeleted(Exception exception, Guid resourceId);
}
