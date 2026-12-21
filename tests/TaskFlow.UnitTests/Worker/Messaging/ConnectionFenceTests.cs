using Microsoft.Extensions.Time.Testing;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

using TaskFlow.Worker.Messaging;

namespace TaskFlow.UnitTests.Worker.Messaging;

public sealed class ConnectionFenceTests
{
  private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

  private static readonly ShutdownEventArgs Lost = new(ShutdownInitiator.Library, 0, "End of stream");
  private static readonly ShutdownEventArgs ClosedByApplication = new(ShutdownInitiator.Application, 200, "Goodbye");

  private ShutdownEventArgs? _channelReason;
  private ShutdownEventArgs? _connectionReason;
  private readonly FakeTimeProvider _time = new();

  private ConnectionFence Fence() =>
    new(channel: null, [() => _channelReason, () => _connectionReason], _time, Interval);

  [Fact]
  public void ConnectionLostWithoutAnEvent_TripsAtTheNextPoll()
  {
    using var fence = Fence();

    _connectionReason = Lost;
    _time.Advance(Interval - TimeSpan.FromMilliseconds(1));
    Assert.False(fence.Lost.IsCancellationRequested);

    _time.Advance(TimeSpan.FromMilliseconds(1));
    Assert.True(fence.Lost.IsCancellationRequested);
    Assert.Equal((FenceSignal.Poll, Lost), (fence.TrippedBy, fence.Reason));
  }

  [Fact]
  public void ChannelLostWithoutAnEvent_TripsAtTheNextPoll()
  {
    using var fence = Fence();

    _channelReason = Lost;
    _time.Advance(Interval);

    Assert.True(fence.Lost.IsCancellationRequested);
    Assert.Equal(FenceSignal.Poll, fence.TrippedBy);
  }

  [Fact]
  public void ClosedByTheApplication_DoesNotTrip()
  {
    using var fence = Fence();

    _channelReason = ClosedByApplication;
    _connectionReason = ClosedByApplication;
    _time.Advance(Interval * 5);

    Assert.False(fence.Lost.IsCancellationRequested);
    Assert.False(fence.IsLost);
    Assert.Equal(FenceSignal.None, fence.TrippedBy);
  }

  [Fact]
  public void AlreadyLostWhenWatched_TripsAtOnce()
  {
    _connectionReason = Lost;

    using var fence = Fence();

    Assert.True(fence.Lost.IsCancellationRequested);
    Assert.Equal(FenceSignal.AlreadyClosed, fence.TrippedBy);
  }

  [Fact]
  public void FirstSignalWins()
  {
    using var fence = Fence();

    fence.Trip();
    _connectionReason = Lost;
    _time.Advance(Interval);

    Assert.Equal(FenceSignal.ChannelEvent, fence.TrippedBy);
  }

  [Fact]
  public void AfterDispose_PollingStops()
  {
    var fence = Fence();
    fence.Dispose();

    _connectionReason = Lost;
    _time.Advance(Interval * 3);

    Assert.True(fence.IsLost);
  }
}
