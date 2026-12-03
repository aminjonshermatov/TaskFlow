using System.Buffers;
using System.IO.Pipelines;
using System.Text;

namespace TaskFlow.Worker.Execution;

internal static class LineReader
{
  public const string TruncatedMarker = " [truncated]";

  private const byte NewLine = (byte)'\n';
  private const byte CarriageReturn = (byte)'\r';

  public static async Task ReadLinesAsync(
    Stream stream,
    int maxLineBytes,
    Func<string, CancellationToken, ValueTask> onLine,
    CancellationToken ct)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);

    var reader = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
    try
    {
      bool skipping = false;

      while (true)
      {
        ReadResult result = await reader.ReadAsync(ct);
        ReadOnlySequence<byte> buffer = result.Buffer;

        while (true)
        {
          SequencePosition? newLine = buffer.PositionOf(NewLine);
          if (newLine is { } position)
          {
            if (!skipping)
            {
              await onLine(Decode(buffer.Slice(0, position), maxLineBytes), ct);
            }

            skipping = false;
            buffer = buffer.Slice(buffer.GetPosition(1, position));
            continue;
          }

          if (skipping)
          {
            buffer = buffer.Slice(buffer.End);
          }
          else if (buffer.Length > maxLineBytes)
          {
            await onLine(Decode(buffer, maxLineBytes), ct);
            skipping = true;
            buffer = buffer.Slice(buffer.End);
          }

          break;
        }

        if (result.IsCompleted)
        {
          if (!skipping && !buffer.IsEmpty)
          {
            await onLine(Decode(buffer, maxLineBytes), ct);
          }

          return;
        }

        reader.AdvanceTo(buffer.Start, buffer.End);
      }
    }
    finally
    {
      await reader.CompleteAsync();
    }
  }

  private static string Decode(ReadOnlySequence<byte> line, int maxLineBytes)
  {
    if (line.Length <= maxLineBytes)
    {
      return Encoding.UTF8.GetString(TrimCarriageReturn(line));
    }

    byte[] rented = ArrayPool<byte>.Shared.Rent(maxLineBytes + 1);
    try
    {
      line.Slice(0, maxLineBytes + 1).CopyTo(rented);

      int cut = maxLineBytes;
      while (cut > 0 && (rented[cut] & 0b1100_0000) == 0b1000_0000)
      {
        cut--;
      }

      return Encoding.UTF8.GetString(rented, 0, cut) + TruncatedMarker;
    }
    finally
    {
      ArrayPool<byte>.Shared.Return(rented);
    }
  }

  private static ReadOnlySequence<byte> TrimCarriageReturn(ReadOnlySequence<byte> line)
  {
    if (!line.IsEmpty && line.Slice(line.Length - 1).FirstSpan[0] == CarriageReturn)
    {
      return line.Slice(0, line.Length - 1);
    }

    return line;
  }
}
