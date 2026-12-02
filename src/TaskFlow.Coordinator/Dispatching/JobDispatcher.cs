using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Options;

namespace TaskFlow.Coordinator.Dispatching;

internal sealed partial class JobDispatcher(
  IOptions<DispatcherOptions> dispatcherOptions,
  IServiceScopeFactory serviceScopeFactory,
  WakeSignal wakeSignal,
  TimeProvider timeProvider,
  ILogger<JobDispatcher> logger) : BackgroundService
{
  protected override async Task ExecuteAsync(CancellationToken ct)
  {
    var wakeTask = wakeSignal.WaitAsync(ct).AsTask();
    while (true)
    {
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
      var delayTask = Task.Delay(dispatcherOptions.Value.TickInterval, timeProvider, cts.Token);

      var winner = await Task.WhenAny(wakeTask, delayTask);
      if (ct.IsCancellationRequested)
      {
        break;
      }
      if (winner == wakeTask)
      {
        await cts.CancelAsync();

        await wakeTask;
        await DoProcess(ct);
        wakeTask = wakeSignal.WaitAsync(ct).AsTask();
      }
      else
      {
        await DoProcess(ct);
      }
    }
  }

  private async Task DoProcess(CancellationToken ct)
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
            ct);
        if (processedJobs > 0)
        {
          LogProcessed(processedJobs);
        }
      }
      catch (Exception ex)
        when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
      {
        LogDispatchTickFailed(ex);
        break;
      }
    } while (processedJobs == dispatcherOptions.Value.BatchSize);
  }

  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processed {ProcessedJobs} jobs.")]
  internal partial void LogProcessed(int processedJobs);

  [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed Dispatch Tick.")]
  internal partial void LogDispatchTickFailed(Exception ex);
}
