namespace TaskFlow.Worker.Execution.Cgroups;

internal sealed partial class CgroupStartupCheck(
  CgroupSubtree cgroups,
  ILogger<CgroupStartupCheck> logger) : IHostedLifecycleService
{
  public async Task StartingAsync(CancellationToken ct)
  {
    try
    {
      await cgroups.InitializeAsync(ct);
    }
    catch (CgroupUnavailableException e)
    {
      LogCgroupUnavailable(e.Message);
      throw;
    }
  }

  public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StartedAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StoppingAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StoppedAsync(CancellationToken ct) => Task.CompletedTask;

  [LoggerMessage(1, LogLevel.Critical, "Delegated cgroup v2 is unavailable, worker will not start: {Reason}")]
  private partial void LogCgroupUnavailable(string reason);
}
