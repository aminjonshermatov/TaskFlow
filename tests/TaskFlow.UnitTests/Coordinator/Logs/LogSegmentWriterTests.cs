using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Logs;

namespace TaskFlow.UnitTests.Coordinator.Logs;

public sealed class LogSegmentWriterTests
{
  [Fact]
  public void Blocks_AreReadOnTheirOwn_AndTogether()
  {
    using var writer = new LogSegmentWriter();
    for (var first = 0; first < 2500; first += 50)
    {
      writer.Add(first, Lines(50, i => $"строка {first + i} \"<\\\u2028\r\n"));
    }

    var content = writer.Complete().ToArray();

    Assert.Equal([(0L, 1000), (1000L, 1000), (2000L, 500)], writer.Blocks.Select(b => (b.FirstSeq, b.LineCount)));
    var second = LogSegments.ReadLines(Slice(content, writer.Blocks[1]));
    Assert.Equal(Enumerable.Range(1000, 1000).Select(i => (long)i), second.Select(line => line.Seq));
    var all = LogSegments.ReadLines(content);
    Assert.Equal(2500, all.Count);
    Assert.Equal("строка 2499 \"<\\\u2028\r\n", all[^1].Text);
    Assert.Equal((LogStream.Stderr, DateTimeOffset.UnixEpoch), (all[1].Stream, all[1].Ts));
  }

  [Fact]
  public void LongLines_EndABlockBySize()
  {
    using var writer = new LogSegmentWriter();

    writer.Add(0, Lines(100, _ => new string('x', 8 * 1024)));
    writer.Complete();

    Assert.True(writer.Blocks.Count > 1);
    Assert.Equal(100, writer.Blocks.Sum(b => b.LineCount));
    Assert.All(writer.Blocks, block => Assert.InRange(block.LineCount, 1, 33));
  }

  [Fact]
  public void MissingSequenceNumbers_ArePreserved()
  {
    using var writer = new LogSegmentWriter();
    writer.Add(0, Lines(2, i => $"{i}"));
    writer.Add(10, Lines(1, i => $"{i}"));

    Assert.Equal([0L, 1L, 10L], LogSegments.ReadLines(writer.Complete().ToArray()).Select(line => line.Seq));
  }

  [Fact]
  public void NoLines_NoContent()
  {
    using var writer = new LogSegmentWriter();
    writer.Add(0, []);

    Assert.Equal(0, writer.Complete().Length);
    Assert.Empty(writer.Blocks);
  }

  private static byte[] Slice(byte[] content, LogBlock block) => content[(int)block.Offset..(int)(block.Offset + block.Length)];

  private static List<LogLine> Lines(int count, Func<int, string> text) =>
    [.. Enumerable.Range(0, count).Select(i => new LogLine(i % 2 == 0 ? LogStream.Stdout : LogStream.Stderr, DateTimeOffset.UnixEpoch, text(i)))];
}
