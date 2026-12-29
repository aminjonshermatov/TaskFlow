using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Triggers;

internal sealed partial class TriggerScheduler(
  IOptions<TriggerOptions> options,
  IServiceScopeFactory scopeFactory,
  TimeProvider timeProvider,
  ILogger<TriggerScheduler> logger) : BackgroundService
{
  private readonly TriggerOptions _options = options.Value;

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (!_options.Enabled)
    {
      return;
    }

    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        await FireDueAsync(stoppingToken);
      }
      catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
      {
        LogTickFailed(exception);
      }

      try
      {
        await Task.Delay(_options.TickInterval, timeProvider, stoppingToken);
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        return;
      }
    }
  }

  private async Task FireDueAsync(CancellationToken ct)
  {
    for (var fired = 0; fired < _options.MaxFiresPerTick; fired++)
    {
      await using var scope = scopeFactory.CreateAsyncScope();
      if (!await scope.ServiceProvider.GetRequiredService<TriggerFirer>().FireNextAsync(ct))
      {
        return;
      }
    }
  }

  [LoggerMessage(1, LogLevel.Error, "Trigger tick failed.")]
  private partial void LogTickFailed(Exception exception);
}
