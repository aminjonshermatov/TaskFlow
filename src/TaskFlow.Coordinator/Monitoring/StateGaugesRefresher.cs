using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Workers;

namespace TaskFlow.Coordinator.Monitoring;

internal sealed partial class StateGaugesRefresher(
  IServiceScopeFactory scopeFactory,
  StateGauges gauges,
  ResourceGauges resourceGauges,
  IOptions<StateGaugesOptions> options,
  IOptions<WorkersOptions> workersOptions,
  TimeProvider timeProvider,
  ILogger<StateGaugesRefresher> logger) : BackgroundService
{
  private readonly StateGaugesOptions _options = options.Value;
  private readonly WorkersOptions _workersOptions = workersOptions.Value;

  internal async Task RefreshOnceAsync(CancellationToken ct)
  {
    await using var scope = scopeFactory.CreateAsyncScope();
    var now = timeProvider.GetUtcNow();
    var snapshot = await scope.ServiceProvider.GetRequiredService<StateSnapshotStore>()
      .ReadAsync(now, _workersOptions.AliveWindow, _options.StuckRunningGrace, ct);
    gauges.Update(snapshot);
    resourceGauges.Update(await scope.ServiceProvider.GetRequiredService<ResourceSnapshotStore>().ReadAsync(now, ct));
  }

  protected override async Task ExecuteAsync(CancellationToken ct)
  {
    using var timer = new PeriodicTimer(_options.RefreshInterval, timeProvider);
    try
    {
      do
      {
        try
        {
          await RefreshOnceAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
          LogRefreshFailed(e);
        }
      }
      while (await timer.WaitForNextTickAsync(ct));
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
  }

  [LoggerMessage(1, LogLevel.Warning, "Reading job and worker state for the gauges failed; the gauges disappear once the last snapshot is stale.")]
  private partial void LogRefreshFailed(Exception exception);
}
