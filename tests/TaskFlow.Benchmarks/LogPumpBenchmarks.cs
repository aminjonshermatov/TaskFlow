using System.Diagnostics.Metrics;
using System.Globalization;

using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Contracts.Logs;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Logs;

namespace TaskFlow.Benchmarks;

[MemoryDiagnoser]
public class LogPumpBenchmarks
{
  private const int Lines = 100_000;

  private readonly string[] _lines = [.. Enumerable.Range(0, Lines).Select(i => i.ToString(CultureInfo.InvariantCulture))];
  private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();

  [Benchmark]
  public async Task WriteAndFinish()
  {
    var publisher = new ConfirmingPublisher();
    await using var pump = new LogPump(
      Guid.CreateVersion7(), 1, publisher,
      new LogPumpOptions { BufferCapacity = Lines, MaxBytesPerAttempt = 1L << 30, FlushTimeout = TimeSpan.FromSeconds(30) },
      TimeProvider.System, new WorkerMetrics(_provider.GetRequiredService<IMeterFactory>()), NullLogger.Instance);

    foreach (var line in _lines)
    {
      await pump.WriteLineAsync(OutputStream.Stdout, line, CancellationToken.None);
    }
    await pump.FinishAsync();

    if (publisher.Lines != Lines)
    {
      throw new InvalidOperationException($"Expected {Lines} lines, published {publisher.Lines}.");
    }
  }

  private sealed class ConfirmingPublisher : ILogBatchPublisher
  {
    private static readonly Task<bool> Confirmed = Task.FromResult(true);

    public long Lines { get; private set; }

    public ValueTask<Task<bool>> SendAsync(LogBatch batch, CancellationToken ct)
    {
      Lines += batch.Lines.Count;
      return ValueTask.FromResult(Confirmed);
    }
  }
}
