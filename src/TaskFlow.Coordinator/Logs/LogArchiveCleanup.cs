using Microsoft.Extensions.Options;

using TaskFlow.Persistence.Storage;

namespace TaskFlow.Coordinator.Logs;

internal sealed record LogCleanupResult(int MovedAttempts, int DeletedBatches, int DeletedSegments);

internal sealed partial class LogArchiveCleanup(
  IServiceScopeFactory scopeFactory,
  IObjectStorage storage,
  LogArchiveMetrics metrics,
  IOptions<LogArchiveOptions> archiveOptions,
  TimeProvider timeProvider,
  ILogger<LogArchiveCleanup> logger) : BackgroundService
{
  private const int SegmentsPerRead = 100;

  private readonly LogArchiveOptions _options = archiveOptions.Value;

  public async Task<LogCleanupResult> CleanupOnceAsync(CancellationToken ct)
  {
    var now = timeProvider.GetUtcNow();
    var deletedBatches = await DeleteExpiredBatchesAsync(now - _options.TotalRetention, ct);
    var moved = await MoveAsync(now - _options.Retention, ct);
    var deletedSegments = await DeleteExpiredSegmentsAsync(now - _options.TotalRetention, ct);
    return new LogCleanupResult(moved, deletedBatches, deletedSegments);
  }

  private async Task<int> DeleteExpiredBatchesAsync(DateTimeOffset cutoff, CancellationToken ct)
  {
    var total = 0;
    int deleted;
    do
    {
      await using var scope = scopeFactory.CreateAsyncScope();
      deleted = await scope.ServiceProvider.GetRequiredService<LogArchiveStore>()
        .DeleteArchivedBeforeAsync(cutoff, _options.CleanupChunk, ct);
      total += deleted;
    }
    while (deleted == _options.CleanupChunk);
    return total;
  }

  private async Task<int> MoveAsync(DateTimeOffset cutoff, CancellationToken ct)
  {
    IReadOnlyList<LogAttempt> attempts;
    await using (var scope = scopeFactory.CreateAsyncScope())
    {
      attempts = await scope.ServiceProvider.GetRequiredService<LogSegmentStore>().FindMovableAsync(cutoff, ct);
    }

    var moved = 0;
    foreach (var attempt in attempts)
    {
      try
      {
        await using var scope = scopeFactory.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<LogSegmentStore>().MoveAsync(attempt, cutoff, ct))
        {
          metrics.Moved(LogArchiveMetrics.MoveOk);
          moved++;
        }
      }
      catch (Exception exception) when (!ct.IsCancellationRequested)
      {
        metrics.Moved(LogArchiveMetrics.MoveFailed);
        LogMoveFailed(exception, attempt.JobId, attempt.Attempt);
        if (!await storage.IsAvailableAsync(ct))
        {
          LogStorageUnavailable(attempts.Count - moved);
          break;
        }
      }
    }
    return moved;
  }

  private async Task<int> DeleteExpiredSegmentsAsync(DateTimeOffset cutoff, CancellationToken ct)
  {
    var total = 0;
    int found;
    do
    {
      await using var scope = scopeFactory.CreateAsyncScope();
      var store = scope.ServiceProvider.GetRequiredService<LogSegmentStore>();
      var expired = await store.FindExpiredAsync(cutoff, SegmentsPerRead, ct);
      foreach (var segment in expired)
      {
        await store.DeleteAsync(segment, ct);
      }
      found = expired.Count;
      total += found;
    }
    while (found == SegmentsPerRead);
    return total;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (!_options.Enabled)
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
          var result = await CleanupOnceAsync(stoppingToken);
          if (result is not { MovedAttempts: 0, DeletedBatches: 0, DeletedSegments: 0 })
          {
            LogCleaned(result.MovedAttempts, result.DeletedBatches, result.DeletedSegments);
          }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
          LogCleanupFailed(e);
        }
      }
      while (await timer.WaitForNextTickAsync(stoppingToken));
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Log archive: moved {Attempts} attempts to the storage, deleted {Batches} expired batches and {Segments} expired objects.")]
  private partial void LogCleaned(int attempts, int batches, int segments);

  [LoggerMessage(2, LogLevel.Warning, "Cleaning up the log archive failed; next try at the next interval.")]
  private partial void LogCleanupFailed(Exception exception);

  [LoggerMessage(3, LogLevel.Warning, "The log of job {JobId}, attempt {Attempt} was not moved to the storage; it stays in Postgres.")]
  private partial void LogMoveFailed(Exception exception, Guid jobId, int attempt);

  [LoggerMessage(4, LogLevel.Warning, "The storage is unavailable; {Attempts} attempts stay in Postgres until the next interval.")]
  private partial void LogStorageUnavailable(int attempts);
}
