using System.Collections.Concurrent;

using TaskFlow.Worker.Execution;

namespace TaskFlow.UnitTests.Fixtures;

internal sealed class CollectingOutputSink : IOutputSink
{
  private readonly ConcurrentQueue<(OutputStream Stream, string Line)> _lines = new();

  public IReadOnlyList<string> Stdout => [.. _lines.Where(l => l.Stream == OutputStream.Stdout).Select(l => l.Line)];

  public IReadOnlyList<string> Stderr => [.. _lines.Where(l => l.Stream == OutputStream.Stderr).Select(l => l.Line)];

  public ValueTask WriteLineAsync(OutputStream stream, string line, CancellationToken ct)
  {
    _lines.Enqueue((stream, line));
    return ValueTask.CompletedTask;
  }
}
