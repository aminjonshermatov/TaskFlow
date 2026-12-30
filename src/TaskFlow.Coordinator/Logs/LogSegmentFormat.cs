using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using TaskFlow.Contracts.Logs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Logs;

internal sealed record LogBlock(long FirstSeq, int LineCount, long Offset, int Length);

internal sealed record StoredLogLine(long Seq, LogStream Stream, DateTimeOffset Ts, string Text);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(StoredLogLine))]
[JsonSerializable(typeof(IReadOnlyList<LogBlock>))]
internal sealed partial class LogSegmentJsonContext : JsonSerializerContext
{
  public static LogSegmentJsonContext Readable { get; } = new(new JsonSerializerOptions
  {
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    Converters = { new JsonStringEnumConverter<LogStream>() },
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
  });
}

internal static class LogSegments
{
  public static string KeyOf(JobLogSegment segment) =>
    $"logs/{segment.JobId}/{segment.Attempt}/{segment.FirstSeq}-{segment.EndSeq}.jsonl.gz";

  public static List<StoredLogLine> ReadLines(byte[] blocks)
  {
    using var reader = new StreamReader(new GZipStream(new MemoryStream(blocks), CompressionMode.Decompress));
    List<StoredLogLine> lines = [];
    while (reader.ReadLine() is { } json)
    {
      lines.Add(JsonSerializer.Deserialize(json, LogSegmentJsonContext.Readable.StoredLogLine)
        ?? throw new InvalidDataException("A stored log line is null."));
    }
    return lines;
  }
}

internal sealed class LogSegmentWriter : IDisposable
{
  public const int LinesPerBlock = 1000;
  public const int BytesPerBlock = 256 * 1024;

  private readonly MemoryStream _content = new();
  private readonly MemoryStream _block = new();
  private readonly List<LogBlock> _blocks = [];
  private long _blockFirstSeq;
  private int _blockLines;

  public IReadOnlyList<LogBlock> Blocks => _blocks;

  public void Add(long firstSeq, IReadOnlyList<LogLine> lines)
  {
    for (var i = 0; i < lines.Count; i++)
    {
      var seq = firstSeq + i;
      if (_blockLines == 0)
      {
        _blockFirstSeq = seq;
      }
      var line = new StoredLogLine(seq, lines[i].Stream, lines[i].Ts, lines[i].Text);
      JsonSerializer.Serialize(_block, line, LogSegmentJsonContext.Readable.StoredLogLine);
      _block.WriteByte((byte)'\n');
      _blockLines++;
      if (_blockLines == LinesPerBlock || _block.Length >= BytesPerBlock)
      {
        EndBlock();
      }
    }
  }

  public MemoryStream Complete()
  {
    if (_blockLines > 0)
    {
      EndBlock();
    }
    _content.Position = 0;
    return _content;
  }

  public void Dispose()
  {
    _content.Dispose();
    _block.Dispose();
  }

  private void EndBlock()
  {
    var offset = _content.Length;
    using (var gzip = new GZipStream(_content, CompressionLevel.Optimal, leaveOpen: true))
    {
      gzip.Write(_block.GetBuffer(), 0, (int)_block.Length);
    }
    _blocks.Add(new LogBlock(_blockFirstSeq, _blockLines, offset, (int)(_content.Length - offset)));
    _block.SetLength(0);
    _blockLines = 0;
  }
}
