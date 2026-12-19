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

  public bool IsFull => _newestFirst.Count > limit;

  public void AddBatchNewestFirst(int attempt, long firstSeq, IReadOnlyList<LogLine> lines)
  {
    for (var i = lines.Count - 1; i >= 0 && !IsFull; i--)
    {
      var key = new LogLineKey(attempt, firstSeq + i);
      if (before is { } cursor && key.CompareTo(cursor) >= 0)
      {
        continue;
      }
      _newestFirst.Add(new ArchivedLogLine(key, lines[i]));
    }
  }

  public ArchivedLogPage Build()
  {
    var hasOlder = _newestFirst.Count > limit;
    var page = _newestFirst.Take(limit).Reverse().ToList();
    return new ArchivedLogPage(page, hasOlder && page.Count > 0 ? page[0].Key : null);
  }
}
