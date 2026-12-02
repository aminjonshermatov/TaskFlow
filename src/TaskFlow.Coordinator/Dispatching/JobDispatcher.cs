using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Options;

namespace TaskFlow.Coordinator.Dispatching;

internal sealed partial class JobDispatcher(
  IOptions<DispatcherOptions> dispatcherOptions,
  IServiceScopeFactory serviceScopeFactory,
  TimeProvider timeProvider,
  ILogger<JobDispatcher> logger) : BackgroundService
{
  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    using var timer = new PeriodicTimer(dispatcherOptions.Value.TickInterval, timeProvider);

    do
    {
      int processedJobs;
      do
      {
        try
        {
          await using var scope = serviceScopeFactory.CreateAsyncScope();

          processedJobs = await scope
            .ServiceProvider
            .GetRequiredService<IDueJobDispatcher>()
            .DispatchDueAsync(
              dispatcherOptions.Value.IdleInTransactionSessionTimeout,
              dispatcherOptions.Value.BatchSize,
              stoppingToken);
          if (processedJobs > 0)
          {
            LogProcessed(processedJobs);
          }
        }
        catch (Exception ex)
          when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
          LogDispatchTickFailed(ex);
          break;
        }
      } while (processedJobs == dispatcherOptions.Value.BatchSize);
    } while (await timer.WaitForNextTickAsync(stoppingToken));
  }

  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processed {ProcessedJobs} jobs.")]
  internal partial void LogProcessed(int processedJobs);

  [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed Dispatch Tick.")]
  internal partial void LogDispatchTickFailed(Exception ex);
}
