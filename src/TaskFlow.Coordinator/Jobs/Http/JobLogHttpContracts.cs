using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Logs;

namespace TaskFlow.Coordinator.Jobs.Http;

public sealed record JobLogLineHttpResponse(int Attempt, long Seq, string Stream, DateTimeOffset Ts, string Text);

public sealed record JobLogCursorHttpResponse(int Attempt, long Seq);

public sealed record JobLogPageHttpResponse(IReadOnlyList<JobLogLineHttpResponse> Lines, JobLogCursorHttpResponse? NextBefore)
{
  internal static JobLogPageHttpResponse FromPage(ArchivedLogPage page) => new(
    [.. page.Lines.Select(l => new JobLogLineHttpResponse(
      l.Key.Attempt, l.Key.Seq, StreamName(l.Line.Stream), l.Line.Ts, l.Line.Text))],
    page.NextBefore is { } next ? new JobLogCursorHttpResponse(next.Attempt, next.Seq) : null);

  private static string StreamName(LogStream stream) => stream switch
  {
    LogStream.Stdout => "stdout",
    LogStream.Stderr => "stderr",
    _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, null),
  };
}
