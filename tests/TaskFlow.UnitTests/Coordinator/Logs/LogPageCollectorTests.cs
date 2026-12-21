using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Logs;

namespace TaskFlow.UnitTests.Coordinator.Logs;

public sealed class LogPageCollectorTests
{
  private static LogLine Line(string text) => new(LogStream.Stdout, DateTimeOffset.UnixEpoch, text);

  private static IReadOnlyList<LogLine> Lines(int from, int count) =>
    [.. Enumerable.Range(from, count).Select(i => Line(i.ToString(System.Globalization.CultureInfo.InvariantCulture)))];

  [Fact]
  public void Without_cursor_takes_the_newest_lines_in_ascending_order()
  {
    var collector = new LogPageCollector(before: null, limit: 3);

    collector.AddBatchNewestFirst(1, 4, Lines(4, 4));

    var page = collector.Build();
    Assert.Equal([5L, 6L, 7L], page.Lines.Select(l => l.Key.Seq));
    Assert.Equal(["5", "6", "7"], page.Lines.Select(l => l.Line.Text));
    Assert.Equal(new LogLineKey(1, 5), page.NextBefore);
  }

  [Fact]
  public void Cursor_in_the_middle_of_a_batch_cuts_that_batch()
  {
    var collector = new LogPageCollector(new LogLineKey(1, 6), limit: 10);

    collector.AddBatchNewestFirst(1, 4, Lines(4, 4));
    collector.AddBatchNewestFirst(1, 0, Lines(0, 4));

    var page = collector.Build();
    Assert.Equal([0L, 1L, 2L, 3L, 4L, 5L], page.Lines.Select(l => l.Key.Seq));
    Assert.Null(page.NextBefore);
  }

  [Fact]
  public void Page_crosses_attempts_and_keeps_their_order()
  {
    var collector = new LogPageCollector(before: null, limit: 3);

    collector.AddBatchNewestFirst(2, 0, Lines(0, 2));
    collector.AddBatchNewestFirst(1, 0, Lines(0, 2));

    var page = collector.Build();
    Assert.Equal(
      [new LogLineKey(1, 1), new LogLineKey(2, 0), new LogLineKey(2, 1)],
      page.Lines.Select(l => l.Key));
    Assert.Equal(new LogLineKey(1, 1), page.NextBefore);
  }

  [Fact]
  public void Exactly_limit_lines_in_total_has_no_next_page()
  {
    var collector = new LogPageCollector(before: null, limit: 4);

    collector.AddBatchNewestFirst(1, 0, Lines(0, 4));

    var page = collector.Build();
    Assert.Equal(4, page.Lines.Count);
    Assert.Null(page.NextBefore);
  }

  [Fact]
  public void End_markers_without_lines_do_not_count()
  {
    var collector = new LogPageCollector(before: null, limit: 2);

    collector.AddBatchNewestFirst(1, 3, []);
    collector.AddBatchNewestFirst(1, 0, Lines(0, 3));

    var page = collector.Build();
    Assert.Equal([1L, 2L], page.Lines.Select(l => l.Key.Seq));
    Assert.Equal(new LogLineKey(1, 1), page.NextBefore);
  }

  [Fact]
  public void Collector_reports_full_once_it_has_more_than_limit_lines()
  {
    var collector = new LogPageCollector(before: null, limit: 2);

    collector.AddBatchNewestFirst(1, 0, Lines(0, 2));
    Assert.False(collector.IsFull);

    collector.AddBatchNewestFirst(0, 0, Lines(0, 1));
    Assert.True(collector.IsFull);
  }
}
