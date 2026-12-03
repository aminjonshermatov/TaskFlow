using System.Text;

using TaskFlow.Worker.Execution;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class LineReaderTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task SplitsLines()
  {
    var lines = await ReadAsync("a\nbb\n\nccc\n", maxLineBytes: 100);

    Assert.Equal(["a", "bb", "", "ccc"], lines);
  }

  [Fact]
  public async Task EmitsLastLineWithoutNewLine()
  {
    var lines = await ReadAsync("a\nlast", maxLineBytes: 100);

    Assert.Equal(["a", "last"], lines);
  }

  [Fact]
  public async Task EmptyStreamHasNoLines()
  {
    var lines = await ReadAsync("", maxLineBytes: 100);

    Assert.Empty(lines);
  }

  [Fact]
  public async Task StripsCarriageReturn()
  {
    var lines = await ReadAsync("a\r\nb\r\n", maxLineBytes: 100);

    Assert.Equal(["a", "b"], lines);
  }

  [Fact]
  public async Task LineOfExactlyMaxIsKept()
  {
    var lines = await ReadAsync("12345\nx\n", maxLineBytes: 5);

    Assert.Equal(["12345", "x"], lines);
  }

  [Fact]
  public async Task LongLineIsTruncatedAndRestDropped()
  {
    var lines = await ReadAsync("1234567890\nnext\n", maxLineBytes: 5);

    Assert.Equal(["12345" + LineReader.TruncatedMarker, "next"], lines);
  }

  [Fact]
  public async Task LongLineSpanningManyReadsIsTruncatedOnce()
  {
    string longLine = new('x', 100_000);

    var lines = await ReadAsync(longLine + "\nnext\n", maxLineBytes: 8);

    Assert.Equal(["xxxxxxxx" + LineReader.TruncatedMarker, "next"], lines);
  }

  [Fact]
  public async Task LongLastLineWithoutNewLineIsTruncated()
  {
    var lines = await ReadAsync(new string('x', 100_000), maxLineBytes: 8);

    Assert.Equal(["xxxxxxxx" + LineReader.TruncatedMarker], lines);
  }

  [Fact]
  public async Task TruncationDoesNotSplitMultiByteCharacter()
  {
    var lines = await ReadAsync("яяяя\n", maxLineBytes: 5);

    Assert.Equal(["яя" + LineReader.TruncatedMarker], lines);
  }

  [Fact]
  public async Task MultiByteCharacterAcrossReadBoundaryIsDecoded()
  {
    string line = new string('a', 4095) + "я";

    var lines = await ReadAsync(line + "\n", maxLineBytes: 8192);

    Assert.Equal([line], lines);
  }

  private static async Task<List<string>> ReadAsync(string content, int maxLineBytes)
  {
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
    var lines = new List<string>();

    await LineReader.ReadLinesAsync(
      stream,
      maxLineBytes,
      (line, _) =>
      {
        lines.Add(line);
        return ValueTask.CompletedTask;
      },
      Ct);

    return lines;
  }
}
