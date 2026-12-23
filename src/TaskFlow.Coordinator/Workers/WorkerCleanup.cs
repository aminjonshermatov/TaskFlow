using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Workers;

internal sealed partial class WorkerCleanup(
  IServiceScopeFactory scopeFactory,
  IOptions<WorkersOptions> options,
  TimeProvider timeProvider,
  ILogger<WorkerCleanup> logger) : BackgroundService
{
  private readonly WorkersOptions _options = options.Value;

  private async Task<int> CleanupOnceAsync(CancellationToken ct)
  {
    await using var scope = scopeFactory.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<WorkerStore>()
      .DeleteSeenBeforeAsync(timeProvider.GetUtcNow() - _options.Retention, ct);
  }

  protected override async Task ExecuteAsync(CancellationToken ct)
  {
    using var timer = new PeriodicTimer(_options.CleanupInterval, timeProvider);
    try
    {
      do
      {
        try
        {
          var deleted = await CleanupOnceAsync(ct);
          if (deleted > 0)
          {
            LogCleaned(deleted);
          }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
          LogCleanupFailed(e);
        }
      }
      while (await timer.WaitForNextTickAsync(ct));
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Deleted {Count} workers not seen for longer than the retention.")]
  private partial void LogCleaned(int count);

  [LoggerMessage(2, LogLevel.Warning, "Cleaning up workers failed; next try at the next interval.")]
  private partial void LogCleanupFailed(Exception exception);
}
