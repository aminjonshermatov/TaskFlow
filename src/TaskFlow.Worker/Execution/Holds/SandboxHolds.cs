using System.ComponentModel;
using System.Diagnostics;

using Microsoft.Extensions.Options;

using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Terminals;

namespace TaskFlow.Worker.Execution.Holds;

internal sealed record SandboxToHold(
  Guid JobId,
  int Attempt,
  TimeSpan Duration,
  ProcessStartInfo Keeper,
  TerminalAttempt Terminals,
  JobCgroup Cgroup,
  Func<Task> CleanupAsync);

internal sealed partial class SandboxHolds(
  AttemptTerminals terminals,
  IOptions<SandboxHoldOptions> options,
  WorkerMetrics metrics,
  TimeProvider timeProvider,
  ILogger<SandboxHolds> logger) : IHostedService
{
  private static readonly TimeSpan KeeperTimeout = TimeSpan.FromSeconds(5);
  private static readonly TimeSpan KeeperPollInterval = TimeSpan.FromMilliseconds(20);

  private readonly Lock _lock = new();
  private readonly List<HeldSandbox> _held = [];
  private int _taken;
  private bool _stopping;

  public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public async Task StopAsync(CancellationToken cancellationToken)
  {
    HeldSandbox[] held;
    lock (_lock)
    {
      _stopping = true;
      held = [.. _held];
    }
    foreach (var sandbox in held)
    {
      sandbox.Release();
    }
    await Task.WhenAll(held.Select(sandbox => sandbox.Completion)).WaitAsync(cancellationToken);
  }

  public async Task<HeldSandbox?> TryHoldAsync(SandboxToHold sandbox)
  {
    if (!TryTakePlace())
    {
      LogNoPlace(sandbox.JobId, sandbox.Attempt, options.Value.MaxHeld);
      return null;
    }

    Process? keeper = null;
    try
    {
      await sandbox.Cgroup.KillSingleProcessOnOomAsync(CancellationToken.None);
      keeper = Process.Start(sandbox.Keeper) ?? throw new InvalidOperationException("The keeper did not start.");
      keeper.StandardInput.Close();
      if (!await IsReadyAsync(sandbox, keeper))
      {
        throw new InvalidOperationException("The sandbox did not open.");
      }
    }
    catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
    {
      LogNotHeld(exception, sandbox.JobId, sandbox.Attempt);
      keeper?.Dispose();
      FreePlace();
      return null;
    }

    var held = new HeldSandbox(
      sandbox, keeper, terminals.Register(sandbox.Terminals), timeProvider.GetUtcNow() + sandbox.Duration, timeProvider, OnReleased);
    metrics.SandboxHeld(1);
    LogHeld(held.JobId, held.Attempt, held.Until);
    lock (_lock)
    {
      if (!held.Completion.IsCompleted)
      {
        _held.Add(held);
      }
      if (_stopping)
      {
        held.Release();
      }
    }
    return held;
  }

  public int Release(Guid jobId, int? attempt = null)
  {
    HeldSandbox[] found;
    lock (_lock)
    {
      found = [.. _held.Where(held => held.JobId == jobId && (attempt is null || held.Attempt == attempt))];
    }
    foreach (var held in found)
    {
      held.Release();
    }
    return found.Length;
  }

  private bool TryTakePlace()
  {
    lock (_lock)
    {
      if (_stopping || _taken >= options.Value.MaxHeld)
      {
        return false;
      }
      _taken++;
      return true;
    }
  }

  private void FreePlace()
  {
    lock (_lock)
    {
      _taken--;
    }
  }

  private void OnReleased(HeldSandbox held, SandboxReleaseReason reason)
  {
    lock (_lock)
    {
      _held.Remove(held);
      _taken--;
    }
    metrics.SandboxHeld(-1);
    LogReleased(held.JobId, held.Attempt, reason);
  }

  private async Task<bool> IsReadyAsync(SandboxToHold sandbox, Process keeper)
  {
    var started = timeProvider.GetTimestamp();
    while (!keeper.HasExited && timeProvider.GetElapsedTime(started) < KeeperTimeout)
    {
      using var entrance = await SandboxEntrance.FindAsync(sandbox.Cgroup, CancellationToken.None);
      if (entrance is not null)
      {
        return true;
      }
      await Task.Delay(KeeperPollInterval, timeProvider);
    }
    return false;
  }

  [LoggerMessage(1, LogLevel.Information, "Job {JobId} attempt {Attempt}: the sandbox is held until {Until}.")]
  private partial void LogHeld(Guid jobId, int attempt, DateTimeOffset until);

  [LoggerMessage(2, LogLevel.Information, "Job {JobId} attempt {Attempt}: the held sandbox is removed ({Reason}).")]
  private partial void LogReleased(Guid jobId, int attempt, SandboxReleaseReason reason);

  [LoggerMessage(3, LogLevel.Warning, "Job {JobId} attempt {Attempt}: the sandbox is not held, all {MaxHeld} places are taken or the worker is stopping.")]
  private partial void LogNoPlace(Guid jobId, int attempt, int maxHeld);

  [LoggerMessage(4, LogLevel.Warning, "Job {JobId} attempt {Attempt}: the sandbox is not held.")]
  private partial void LogNotHeld(Exception exception, Guid jobId, int attempt);
}
