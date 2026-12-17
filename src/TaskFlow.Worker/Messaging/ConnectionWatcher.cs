using MassTransit;
using MassTransit.RabbitMqTransport;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace TaskFlow.Worker.Messaging;

internal interface IConnectionWatcher
{
  ConnectionFence Watch(ReceiveContext delivery);
}

internal sealed class ConnectionWatcher : IConnectionWatcher
{
  public ConnectionFence Watch(ReceiveContext delivery) =>
    delivery.TryGetPayload<ChannelContext>(out var channelContext)
      ? new ConnectionFence(channelContext.Channel)
      : new ConnectionFence(channel: null);
}

internal sealed class ConnectionFence : IDisposable
{
  private readonly IChannel? _channel;
  private readonly CancellationTokenSource _lost = new();

  public ConnectionFence(IChannel? channel)
  {
    _channel = channel;
    if (channel is null)
    {
      return;
    }

    channel.ChannelShutdownAsync += OnChannelShutdownAsync;
    if (channel.CloseReason is { } reason && IsLostReason(reason))
    {
      Trip();
    }
  }

  public CancellationToken Lost => _lost.Token;

  public bool IsLost =>
    _lost.IsCancellationRequested || _channel?.CloseReason is { } reason && IsLostReason(reason);

  public void Trip()
  {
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
    if (_channel is not null)
    {
      _channel.ChannelShutdownAsync -= OnChannelShutdownAsync;
    }
    _lost.Dispose();
  }

  private static bool IsLostReason(ShutdownEventArgs reason) => reason.Initiator != ShutdownInitiator.Application;

  private Task OnChannelShutdownAsync(object sender, ShutdownEventArgs reason)
  {
    if (IsLostReason(reason))
    {
      Trip();
    }
    return Task.CompletedTask;
  }
}
