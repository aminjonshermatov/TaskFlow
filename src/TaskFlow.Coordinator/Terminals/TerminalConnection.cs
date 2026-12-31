using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

using MassTransit;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Messaging;

namespace TaskFlow.Coordinator.Terminals;

internal sealed class TerminalConnection(Guid sessionId, WebSocket socket, TerminalOptions options, TimeProvider timeProvider)
{
  private const int MaxControlMessageBytes = 1024;
  private const string ResizeType = "resize";
  private const string AckType = "ack";

  private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);
  private static readonly JsonSerializerOptions ControlJson = new(JsonSerializerDefaults.Web);

  private readonly Channel<TerminalOutput> _output = Channel.CreateUnbounded<TerminalOutput>(new UnboundedChannelOptions { SingleReader = true });
  private readonly SessionLiveness _worker = new(options.KeepAliveInterval, options.SilenceTimeout, timeProvider);
  private readonly TaskCompletionSource<Uri> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly TaskCompletionSource<TerminalCloseReason> _workerClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly TaskCompletionSource<TerminalClose> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

  private long _written;

  public void AddHandlers(IReceiveEndpointConfigurator endpoint)
  {
    endpoint.Handler<TerminalReady>(context => Handle(() => _ready.TrySetResult(context.Message.Input)));
    endpoint.Handler<TerminalOutput>(context => Handle(() => _output.Writer.TryWrite(context.Message)));
    endpoint.Handler<TerminalKeepAlive>(_ => Handle(() => { }));
    endpoint.Handler<TerminalClosed>(context => Handle(() =>
    {
      _workerClosed.TrySetResult(context.Message.Reason);
      _output.Writer.TryComplete();
    }));
  }

  public void End(TerminalClose close) => _end.TrySetResult(close);

  public async Task<Uri?> WaitUntilReadyAsync(CancellationToken aborted)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(aborted);
    var delay = Task.Delay(options.ReadyTimeout, timeProvider, timeout.Token);
    var first = await Task.WhenAny(_ready.Task, _workerClosed.Task, _end.Task, delay);
    await timeout.CancelAsync();
    if (first == _ready.Task)
    {
      return await _ready.Task;
    }

    End(first == _workerClosed.Task ? TerminalClose.Of(await _workerClosed.Task)
      : aborted.IsCancellationRequested ? TerminalClose.ClientClosed
      : TerminalClose.NoAnswer);
    return null;
  }

  public async Task RelayAsync(ISendEndpoint input, CancellationToken aborted)
  {
    using var stop = new CancellationTokenSource();
    var receiving = EndOnFailureAsync(ReceiveAsync(input, stop.Token, aborted), stop.Token);
    var sending = EndOnFailureAsync(SendOutputAsync(stop.Token, aborted), stop.Token);
    Task[] watching =
    [
      EndOnFailureAsync(WatchWorkerAsync(stop.Token), stop.Token),
      EndOnFailureAsync(LimitTailAsync(stop.Token), stop.Token),
      EndOnFailureAsync(_worker.SendKeepAlivesAsync(ct => input.Send(new TerminalKeepAlive(sessionId), ct), stop.Token), stop.Token),
    ];

    var close = await _end.Task;
    await stop.CancelAsync();
    await Task.WhenAll(watching);
    if (!await CompletedAsync(sending))
    {
      socket.Abort();
    }
    await CloseSocketAsync(close);
    if (!await CompletedAsync(receiving))
    {
      socket.Abort();
    }
    await Task.WhenAll(sending, receiving);

    if (!_workerClosed.Task.IsCompleted && close != TerminalClose.WorkerLost)
    {
      await CloseWorkerAsync(input);
    }
  }

  public async Task<TerminalClose> CloseAsync()
  {
    var close = await _end.Task;
    await CloseSocketAsync(close);
    return close;
  }

  private Task Handle(Action action)
  {
    _worker.Heard();
    action();
    return Task.CompletedTask;
  }

  private async Task SendOutputAsync(CancellationToken stop, CancellationToken aborted)
  {
    long written = 0;
    await foreach (var output in _output.Reader.ReadAllAsync(stop))
    {
      if (output.Offset < written)
      {
        continue;
      }
      if (output.Offset > written)
      {
        End(TerminalClose.Failed);
        return;
      }

      written += output.Data.Length;
      Volatile.Write(ref _written, written);
      await socket.SendAsync(output.Data.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, aborted);
    }
    End(TerminalClose.Of(await _workerClosed.Task));
  }

  private async Task ReceiveAsync(ISendEndpoint input, CancellationToken stop, CancellationToken aborted)
  {
    var buffer = new byte[TerminalLimits.MaxChunkBytes];
    long offset = 0;
    long acknowledged = 0;
    var filled = 0;
    while (true)
    {
      ValueWebSocketReceiveResult received;
      try
      {
        received = await socket.ReceiveAsync(buffer.AsMemory(filled), aborted);
      }
      catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
      {
        End(TerminalClose.ClientClosed);
        return;
      }

      if (received.MessageType == WebSocketMessageType.Close)
      {
        End(TerminalClose.ClientClosed);
        return;
      }
      if (stop.IsCancellationRequested)
      {
        filled = 0;
        continue;
      }

      try
      {
        if (received.MessageType == WebSocketMessageType.Binary)
        {
          if (received.Count > 0)
          {
            await input.Send(new TerminalInput(sessionId, offset, buffer.AsSpan(0, received.Count).ToArray()), stop);
            offset += received.Count;
          }
          continue;
        }

        filled += received.Count;
        if (filled > MaxControlMessageBytes)
        {
          End(TerminalClose.InvalidMessage);
          filled = 0;
        }
        else if (received.EndOfMessage)
        {
          switch (ParseControl(buffer.AsSpan(0, filled)))
          {
            case { Type: ResizeType } resize when TerminalLimits.IsSize(resize.Columns) && TerminalLimits.IsSize(resize.Rows):
              await input.Send(new TerminalResize(sessionId, resize.Columns, resize.Rows), stop);
              break;
            case { Type: AckType } ack when ack.Offset > acknowledged && ack.Offset <= Volatile.Read(ref _written):
              acknowledged = ack.Offset;
              await input.Send(new TerminalAck(sessionId, acknowledged), stop);
              break;
            default:
              End(TerminalClose.InvalidMessage);
              break;
          }
          filled = 0;
        }
      }
      catch (OperationCanceledException) when (stop.IsCancellationRequested)
      {
        filled = 0;
      }
    }
  }

  private static ControlMessage? ParseControl(ReadOnlySpan<byte> json)
  {
    try
    {
      return JsonSerializer.Deserialize<ControlMessage>(json, ControlJson);
    }
    catch (JsonException)
    {
      return null;
    }
  }

  private async Task WatchWorkerAsync(CancellationToken stop)
  {
    await _worker.WaitForSilenceAsync(stop);
    End(TerminalClose.WorkerLost);
  }

  private async Task LimitTailAsync(CancellationToken stop)
  {
    var reason = await _workerClosed.Task.WaitAsync(stop);
    await Task.Delay(TerminalLimits.TailTimeout, timeProvider, stop);
    End(TerminalClose.Of(reason));
  }

  private async Task CloseWorkerAsync(ISendEndpoint input)
  {
    using var timeout = new CancellationTokenSource(CloseTimeout, timeProvider);
    try
    {
      await input.Send(new TerminalClosed(sessionId, TerminalCloseReason.ClientClosed), timeout.Token);
      await _workerClosed.Task.WaitAsync(timeout.Token);
    }
    catch (OperationCanceledException) when (timeout.IsCancellationRequested)
    {
    }
  }

  private async Task CloseSocketAsync(TerminalClose close)
  {
    if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
    {
      return;
    }
    using var timeout = new CancellationTokenSource(CloseTimeout, timeProvider);
    try
    {
      await socket.CloseOutputAsync(close.Status, close.Reason, timeout.Token);
    }
    catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
    {
    }
  }

  private async Task<bool> CompletedAsync(Task task)
  {
    try
    {
      await task.WaitAsync(CloseTimeout, timeProvider);
      return true;
    }
    catch (TimeoutException)
    {
      return false;
    }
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
    catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
    {
      End(TerminalClose.ClientClosed);
    }
    catch (Exception)
    {
      End(TerminalClose.Failed);
    }
  }

  private sealed record ControlMessage(string? Type, int Columns, int Rows, long Offset);
}
