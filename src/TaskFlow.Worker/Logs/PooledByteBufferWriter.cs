using System.Buffers;

namespace TaskFlow.Worker.Logs;

internal sealed class PooledByteBufferWriter(int initialCapacity) : IBufferWriter<byte>
{
  private byte[] _buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
  private int _written;

  public int WrittenCount => _written;

  public void Advance(int count) => _written += count;

  public Memory<byte> GetMemory(int sizeHint = 0)
  {
    Ensure(sizeHint);
    return _buffer.AsMemory(_written);
  }

  public Span<byte> GetSpan(int sizeHint = 0)
  {
    Ensure(sizeHint);
    return _buffer.AsSpan(_written);
  }

  public byte[] Detach()
  {
    var buffer = _buffer;
    _buffer = [];
    return buffer;
  }

  public void ReturnToPool()
  {
    if (_buffer.Length > 0)
    {
      ArrayPool<byte>.Shared.Return(_buffer);
      _buffer = [];
    }
  }

  private void Ensure(int sizeHint)
  {
    var needed = _written + Math.Max(sizeHint, 1);
    if (needed <= _buffer.Length)
    {
      return;
    }

    var bigger = ArrayPool<byte>.Shared.Rent(Math.Max(needed, _buffer.Length * 2));
    _buffer.AsSpan(0, _written).CopyTo(bigger);
    ArrayPool<byte>.Shared.Return(_buffer);
    _buffer = bigger;
  }
}
