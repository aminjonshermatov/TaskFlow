using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Logs;

internal sealed partial class LogArchiveCleanup(
  IServiceScopeFactory scopeFactory,
  IOptions<LogArchiveOptions> archiveOptions,
  TimeProvider timeProvider,
  ILogger<LogArchiveCleanup> logger) : BackgroundService
{
  private readonly LogArchiveOptions _options = archiveOptions.Value;

  public async Task<int> CleanupOnceAsync(CancellationToken ct)
  {
    var cutoff = timeProvider.GetUtcNow() - _options.Retention;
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
          var deleted = await CleanupOnceAsync(stoppingToken);
          if (deleted > 0)
          {
            LogCleaned(deleted);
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

  [LoggerMessage(1, LogLevel.Information, "Deleted {Count} archived log batches older than the retention.")]
  private partial void LogCleaned(int count);

  [LoggerMessage(2, LogLevel.Warning, "Cleaning up the log archive failed; next try at the next interval.")]
  private partial void LogCleanupFailed(Exception exception);
}
