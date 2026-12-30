using TaskFlow.Contracts.Logs;

namespace TaskFlow.Coordinator.Logs;

internal readonly record struct LogLineKey(int Attempt, long Seq) : IComparable<LogLineKey>
{
  public int CompareTo(LogLineKey other) =>
    Attempt != other.Attempt ? Attempt.CompareTo(other.Attempt) : Seq.CompareTo(other.Seq);
}

internal sealed record ArchivedLogLine(LogLineKey Key, LogLine Line);

internal sealed record ArchivedLogPage(IReadOnlyList<ArchivedLogLine> Lines, LogLineKey? NextBefore);

internal sealed class LogPageCollector(LogLineKey? before, int limit)
{
  private readonly List<ArchivedLogLine> _newestFirst = new(limit + 1);

  public int Count => _newestFirst.Count;

  public int Missing => limit + 1 - _newestFirst.Count;

  public bool IsFull => Missing <= 0;

  public void AddBatchNewestFirst(int attempt, long firstSeq, IReadOnlyList<LogLine> lines)
  {
    for (var i = lines.Count - 1; i >= 0 && !IsFull; i--)
    {
      Add(new LogLineKey(attempt, firstSeq + i), lines[i]);
    }
  }

  public void AddNewestFirst(int attempt, IReadOnlyList<StoredLogLine> lines)
  {
    for (var i = lines.Count - 1; i >= 0 && !IsFull; i--)
    {
      Add(new LogLineKey(attempt, lines[i].Seq), new LogLine(lines[i].Stream, lines[i].Ts, lines[i].Text));
    }
  }

  public ArchivedLogPage Build()
  {
    var hasOlder = _newestFirst.Count > limit;
    var page = _newestFirst.Take(limit).Reverse().ToList();
    return new ArchivedLogPage(page, hasOlder && page.Count > 0 ? page[0].Key : null);
  }

  public ArchivedLogPage BuildPartial()
  {
    var page = _newestFirst.Take(limit).Reverse().ToList();
    return new ArchivedLogPage(page, page[0].Key);
  }

  private void Add(LogLineKey key, LogLine line)
  {
    if (before is not { } cursor || key.CompareTo(cursor) < 0)
    {
      _newestFirst.Add(new ArchivedLogLine(key, line));
    }
  }
}
