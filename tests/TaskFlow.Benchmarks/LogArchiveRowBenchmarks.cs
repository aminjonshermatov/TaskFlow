using System.Globalization;
using System.Text.Json;

using BenchmarkDotNet.Attributes;

using TaskFlow.Contracts.Logs;

namespace TaskFlow.Benchmarks;

[MemoryDiagnoser]
public class LogArchiveRowBenchmarks
{
  private byte[] _message = [];

  [GlobalSetup]
  public void Setup()
  {
    var at = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    var lines = Enumerable.Range(0, 64)
      .Select(i => new LogLine(LogStream.Stdout, at, string.Create(CultureInfo.InvariantCulture, $"line {i} of a chatty job, some text")))
      .ToList();
    _message = JsonSerializer.SerializeToUtf8Bytes(
      new LogBatch(Guid.CreateVersion7(), 1, 0, lines), LogsJsonContext.Default.LogBatch);
  }

  [Benchmark]
  public string ParseAndSerializeLines()
  {
    var batch = JsonSerializer.Deserialize(_message, LogsJsonContext.Default.LogBatch)!;
    return JsonSerializer.Serialize(batch.Lines, LogsJsonContext.Default.IReadOnlyListLogLine);
  }
}
