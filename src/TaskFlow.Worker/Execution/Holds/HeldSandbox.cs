using System.Diagnostics;

using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Messaging;

namespace TaskFlow.Worker.Execution.Holds;

internal enum SandboxReleaseReason
{
  Expired,
  Requested,
  KeeperExited,
}

internal sealed class HeldSandbox : IAsyncDisposable
{
  private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly Task<SandboxReleaseReason> _released;
  private Task? _kept;

  public HeldSandbox(
    SandboxToHold sandbox,
    Process keeper,
    AttemptTerminals.Registration terminals,
    DateTimeOffset until,
    TimeProvider timeProvider,
    Action<HeldSandbox, SandboxReleaseReason> onReleased)
  {
    JobId = sandbox.JobId;
    Attempt = sandbox.Attempt;
    Until = until;
    _released = RunAsync(sandbox, keeper, terminals, timeProvider, onReleased);
  }

  public Guid JobId { get; }

  public int Attempt { get; }

  public DateTimeOffset Until { get; }

  public Task Completion => _kept ?? _released;

  public void Release() => _requested.TrySetResult();

  public void Keep(ConnectionFence fence, Func<Task> onReleased) => _kept = KeepAsync(fence, onReleased);

  public async ValueTask DisposeAsync()
  {
    if (_kept is null)
    {
      Release();
      await _released;
    }
  }

  private async Task KeepAsync(ConnectionFence fence, Func<Task> onReleased)
  {
    using (fence)
    using (fence.Lost.Register(Release))
    {
      await _released;
    }
    await onReleased();
  }

  private async Task<SandboxReleaseReason> RunAsync(
    SandboxToHold sandbox,
    Process keeper,
    AttemptTerminals.Registration terminals,
    TimeProvider timeProvider,
    Action<HeldSandbox, SandboxReleaseReason> onReleased)
  {
    using var stop = new CancellationTokenSource();
    var expired = Task.Delay(sandbox.Duration, timeProvider, stop.Token);
    var exited = keeper.WaitForExitAsync(stop.Token);
    var first = await Task.WhenAny(_requested.Task, expired, exited);
    await stop.CancelAsync();
    var reason = first == expired
      ? SandboxReleaseReason.Expired
      : first == exited ? SandboxReleaseReason.KeeperExited : SandboxReleaseReason.Requested;
    try
    {
      await terminals.DisposeAsync();
      await sandbox.CleanupAsync();
    }
    finally
    {
      keeper.Dispose();
      onReleased(this, reason);
    }
    return reason;
  }
}
