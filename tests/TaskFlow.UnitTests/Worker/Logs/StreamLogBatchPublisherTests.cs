using System.Text.Json;

using TaskFlow.Contracts.Logs;
using TaskFlow.Worker.Logs;

namespace TaskFlow.UnitTests.Worker.Logs;

public sealed class StreamLogBatchPublisherTests
{
  [Fact]
  public void Batch_that_fits_a_message_is_sent_as_is()
  {
    var batch = new LogBatch(Guid.CreateVersion7(), 1, 10, [Line("hello")], IsLast: true);

    var (part, body, length) = Assert.Single(StreamLogBatchPublisher.Split(batch));

    Assert.Same(batch, part);
    var sent = JsonSerializer.Deserialize(body.AsSpan(0, length), LogsJsonContext.Default.LogBatch);
    Assert.NotNull(sent);
    Assert.Equal((batch.JobId, batch.Attempt, batch.FirstSeq, batch.IsLast), (sent.JobId, sent.Attempt, sent.FirstSeq, sent.IsLast));
    Assert.Equal(batch.Lines, sent.Lines);
  }

  [Fact]
  public void Oversized_batch_is_split_into_contiguous_parts_under_the_message_limit()
  {
    var cyrillic = new string('ж', 4096);
    var lines = Enumerable.Range(0, 64).Select(i => Line($"{i}:{cyrillic}")).ToList();
    var batch = new LogBatch(Guid.CreateVersion7(), 3, 1000, lines, IsLast: false);

    var parts = StreamLogBatchPublisher.Split(batch).ToList();

    Assert.True(parts.Count > 1);
    Assert.All(parts, p => Assert.True(p.Length <= StreamLogBatchPublisher.MaxMessageBytes, $"{p.Length} bytes"));
    Assert.Equal(lines, parts.SelectMany(p => p.Batch.Lines));
    var expectedSeq = batch.FirstSeq;
    foreach (var (part, _, _) in parts)
    {
      Assert.Equal(expectedSeq, part.FirstSeq);
      expectedSeq += part.Lines.Count;
    }
  }

  [Fact]
  public void End_marker_stays_only_on_the_last_part()
  {
    var lines = Enumerable.Range(0, 64).Select(_ => Line(new string('\u0001', 8000))).ToList();
    var batch = new LogBatch(Guid.CreateVersion7(), 1, 0, lines, IsLast: true);

    var parts = StreamLogBatchPublisher.Split(batch).Select(p => p.Batch).ToList();

    Assert.True(parts.Count > 1);
    Assert.Equal([.. Enumerable.Repeat(false, parts.Count - 1), true], parts.Select(p => p.IsLast));
  }

  private static LogLine Line(string text) => new(LogStream.Stdout, DateTimeOffset.UnixEpoch, text);
}
