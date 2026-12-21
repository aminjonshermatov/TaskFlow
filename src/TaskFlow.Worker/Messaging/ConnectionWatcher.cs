using MassTransit;
using MassTransit.RabbitMqTransport;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace TaskFlow.Worker.Messaging;

internal interface IConnectionWatcher
{
  ConnectionFence Watch(ReceiveContext delivery);
}

internal sealed class ConnectionWatcher(TimeProvider timeProvider) : IConnectionWatcher
{
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

  public ConnectionFence Watch(ReceiveContext delivery)
  {
    if (!delivery.TryGetPayload<ChannelContext>(out var channelContext))
    {
      return new ConnectionFence(channel: null);
    }

    var channel = channelContext.Channel;
    var connection = channelContext.ConnectionContext.Connection;
    return new ConnectionFence(channel, [() => channel.CloseReason, () => connection.CloseReason], timeProvider, PollInterval);
  }
}

internal enum FenceSignal
{
  None,
  AlreadyClosed,
  ChannelEvent,
  Poll,
}

internal sealed class ConnectionFence : IDisposable
{
  private readonly IChannel? _channel;
  private readonly Func<ShutdownEventArgs?>[] _probes;
  private readonly CancellationTokenSource _lost = new();
  private readonly ITimer? _poll;
  private int _signal;
  private ShutdownEventArgs? _reason;

  public ConnectionFence(IChannel? channel)
    : this(channel, channel is null ? [] : [() => channel.CloseReason], timeProvider: null, pollInterval: default)
  {
  }

  public ConnectionFence(IChannel? channel, Func<ShutdownEventArgs?>[] probes, TimeProvider? timeProvider, TimeSpan pollInterval)
  {
    _channel = channel;
    _probes = probes;

    if (channel is not null)
    {
      channel.ChannelShutdownAsync += OnChannelShutdownAsync;
    }
    if (ProbeLost() is { } closed)
    {
      Trip(FenceSignal.AlreadyClosed, closed);
    }
    if (timeProvider is not null && probes.Length > 0)
    {
      _poll = timeProvider.CreateTimer(_ => Poll(), state: null, pollInterval, pollInterval);
    }
  }

  public CancellationToken Lost => _lost.Token;

  public bool IsLost => _lost.IsCancellationRequested || ProbeLost() is not null;

  public FenceSignal TrippedBy => (FenceSignal)Volatile.Read(ref _signal);

  public ShutdownEventArgs? Reason => Volatile.Read(ref _reason) ?? ProbeLost();

  public void Trip() => Trip(FenceSignal.ChannelEvent, reason: null);

  private void Trip(FenceSignal signal, ShutdownEventArgs? reason)
  {
    if (Interlocked.CompareExchange(ref _signal, (int)signal, (int)FenceSignal.None) == (int)FenceSignal.None)
    {
      Volatile.Write(ref _reason, reason);
    }
    try
    {
      _lost.Cancel();
    }
    catch (ObjectDisposedException)
    {
    }
  }

  public void Dispose()
  {
    _poll?.Dispose();
    if (_channel is not null)
    {
      _channel.ChannelShutdownAsync -= OnChannelShutdownAsync;
    }
    _lost.Dispose();
  }

  private static bool IsLostReason(ShutdownEventArgs reason) => reason.Initiator != ShutdownInitiator.Application;

  private ShutdownEventArgs? ProbeLost()
  {
    foreach (var probe in _probes)
    {
      if (probe() is { } reason && IsLostReason(reason))
      {
        return reason;
      }
    }
    return null;
  }

  private void Poll()
  {
    if (ProbeLost() is { } reason)
    {
      Trip(FenceSignal.Poll, reason);
    }
  }

  private Task OnChannelShutdownAsync(object sender, ShutdownEventArgs reason)
  {
    if (IsLostReason(reason))
    {
      Trip(FenceSignal.ChannelEvent, reason);
    }
    return Task.CompletedTask;
  }
}
