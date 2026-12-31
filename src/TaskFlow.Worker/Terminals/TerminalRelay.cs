using System.Buffers;
using System.ComponentModel;
using System.Threading.Channels;

using MassTransit;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Messaging;
using TaskFlow.Worker.Execution.Terminals;

namespace TaskFlow.Worker.Terminals;

internal sealed class TerminalRelay(
  Guid sessionId, TerminalSession session, ISendEndpoint output, TerminalOptions options, TimeProvider timeProvider)
{
  internal const int MaxPendingInputBytes = 1024 * 1024;

  private const int KilledExitCode = 128 + 9;

  private static readonly TimeSpan AttemptEndLag = TimeSpan.FromSeconds(2);
  private static readonly TimeSpan ShellExitLag = TimeSpan.FromSeconds(1);

  private readonly Channel<byte[]> _input = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
  private readonly Channel<bool> _acks = Channel.CreateBounded<bool>(
    new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
  private readonly SessionLiveness _coordinator = new(options.KeepAliveInterval, options.SilenceTimeout, timeProvider);
  private readonly TaskCompletionSource<TerminalEnd> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

  private long _inputOffset;
  private int _pendingInput;
  private long _acknowledged;

  public void AddHandlers(IReceiveEndpointConfigurator endpoint)
  {
    endpoint.Handler<TerminalInput>(context => Handle(() => OnInput(context.Message)));
    endpoint.Handler<TerminalResize>(context => Handle(() => OnResize(context.Message)));
    endpoint.Handler<TerminalAck>(context => Handle(() => OnAck(context.Message)));
    endpoint.Handler<TerminalKeepAlive>(_ => Handle(() => { }));
    endpoint.Handler<TerminalClosed>(_ => Handle(() => _end.TrySetResult(new TerminalEnd(TerminalCloseReason.ClientClosed))));
  }

  public async Task<TerminalEnd> RunAsync()
  {
    using var stop = new CancellationTokenSource();
    Task[] loops =
    [
      EndOnFailureAsync(PumpOutputAsync(stop.Token), stop.Token),
      EndOnFailureAsync(PumpInputAsync(stop.Token), stop.Token),
      EndOnFailureAsync(WatchCoordinatorAsync(stop.Token), stop.Token),
      EndOnFailureAsync(LimitTailAsync(stop.Token), stop.Token),
      EndOnFailureAsync(_coordinator.SendKeepAlivesAsync(ct => output.Send(new TerminalKeepAlive(sessionId), ct), stop.Token), stop.Token),
    ];
    var end = await _end.Task;
    await stop.CancelAsync();
    await Task.WhenAll(loops);
    return end;
  }

  private Task Handle(Action action)
  {
    _coordinator.Heard();
    action();
    return Task.CompletedTask;
  }

  private void OnInput(TerminalInput message)
  {
    if (message.Offset < _inputOffset)
    {
      return;
    }
    if (message.Offset > _inputOffset)
    {
      _end.TrySetResult(new TerminalEnd(TerminalCloseReason.Failed, "a part of the input was lost"));
      return;
    }

    _inputOffset += message.Data.Length;
    if (Interlocked.Add(ref _pendingInput, message.Data.Length) > MaxPendingInputBytes)
    {
      _end.TrySetResult(new TerminalEnd(TerminalCloseReason.Failed, "the program does not read its input"));
      return;
    }
    _input.Writer.TryWrite(message.Data);
  }

  private void OnResize(TerminalResize message)
  {
    try
    {
      session.Resize(TerminalSize.Of(message.Columns, message.Rows));
    }
    catch (Exception exception) when (exception is ObjectDisposedException or Win32Exception)
    {
    }
  }

  private void OnAck(TerminalAck message)
  {
    Volatile.Write(ref _acknowledged, message.Offset);
    _acks.Writer.TryWrite(true);
  }

  private async Task PumpInputAsync(CancellationToken ct)
  {
    await foreach (var data in _input.Reader.ReadAllAsync(ct))
    {
      try
      {
        await session.WriteAsync(data, ct);
      }
      catch (Exception exception) when (exception is IOException or ObjectDisposedException)
      {
        return;
      }
      Interlocked.Add(ref _pendingInput, -data.Length);
    }
  }

  private async Task PumpOutputAsync(CancellationToken ct)
  {
    long sent = 0;
    while (true)
    {
      var read = await session.Output.ReadAsync(ct);
      var chunk = read.Buffer.Slice(0, Math.Min(read.Buffer.Length, TerminalLimits.MaxChunkBytes));
      if (chunk.Length > 0)
      {
        while (sent + chunk.Length - Volatile.Read(ref _acknowledged) > TerminalLimits.OutputWindowBytes)
        {
          await _acks.Reader.ReadAsync(ct);
        }
        await output.Send(new TerminalOutput(sessionId, sent, chunk.ToArray()), ct);
        sent += chunk.Length;
      }
      else if (read.IsCompleted)
      {
        _end.TrySetResult(new TerminalEnd(await ReasonOfEndAsync(ct)));
        return;
      }
      session.Output.AdvanceTo(chunk.End);
    }
  }

  private async Task WatchCoordinatorAsync(CancellationToken ct)
  {
    await _coordinator.WaitForSilenceAsync(ct);
    _end.TrySetResult(new TerminalEnd(Reason: null, $"no messages from the coordinator for {options.SilenceTimeout}"));
  }

  private async Task LimitTailAsync(CancellationToken ct)
  {
    await session.Exited.WaitAsync(ct);
    var reason = await ReasonOfEndAsync(ct);
    await Task.Delay(TerminalLimits.TailTimeout, timeProvider, ct);
    _end.TrySetResult(new TerminalEnd(reason, "the rest of the output was not delivered in time"));
  }

  private async Task<TerminalCloseReason> ReasonOfEndAsync(CancellationToken ct)
  {
    try
    {
      var exitCode = await session.Exited.WaitAsync(ShellExitLag, timeProvider, ct);
      if (exitCode == KilledExitCode && !session.AttemptEnded.IsCancellationRequested)
      {
        await Task.Delay(AttemptEndLag, timeProvider, session.AttemptEnded);
      }
    }
    catch (Exception exception) when (exception is TimeoutException or OperationCanceledException && !ct.IsCancellationRequested)
    {
    }
    return session.AttemptEnded.IsCancellationRequested ? TerminalCloseReason.AttemptFinished : TerminalCloseReason.ShellExited;
  }

  private async Task EndOnFailureAsync(Task loop, CancellationToken stop)
  {
    try
    {
      await loop;
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
    catch (Exception exception)
    {
      _end.TrySetResult(new TerminalEnd(TerminalCloseReason.Failed, exception.Message));
    }
  }
}

internal sealed record TerminalEnd(TerminalCloseReason? Reason, string? Detail = null);
