using System.Threading.Channels;

namespace TaskFlow.Coordinator.Dispatching;

internal sealed class WakeSignal
{
  private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
  {
    SingleWriter = true,
    SingleReader = true,
    FullMode = BoundedChannelFullMode.DropWrite
  });

  public void Set() => _channel.Writer.TryWrite(true);

  public ValueTask<bool> WaitAsync(CancellationToken ct) => _channel.Reader.ReadAsync(ct);
}
