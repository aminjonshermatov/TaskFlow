using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Logs;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Logs;

namespace TaskFlow.UnitTests.Worker.Logs;

public sealed class LogPumpTests : IDisposable
{
  private const int Attempt = 2;

  private static readonly Guid JobId = Guid.CreateVersion7();
  private static readonly TimeSpan NoBatchWindow = TimeSpan.FromMilliseconds(100);

  private readonly FakeTimeProvider _time = new();
  private readonly RecordingLogBatchPublisher _publisher = new();
  private readonly ServiceProvider _metricsProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
  private readonly MetricCollector<long> _dropped;

  public LogPumpTests()
  {
    _dropped = new MetricCollector<long>(
      _metricsProvider.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.LogLinesDroppedName);
  }

  public void Dispose()
  {
    _dropped.Dispose();
    _metricsProvider.Dispose();
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private LogPump CreatePump(Action<LogPumpOptions>? configure = null)
  {
    var options = new LogPumpOptions();
    configure?.Invoke(options);
    var metrics = new WorkerMetrics(_metricsProvider.GetRequiredService<IMeterFactory>());
    return new LogPump(JobId, Attempt, _publisher, options, _time, metrics, NullLogger.Instance);
  }

  private long Dropped(LogDropReason reason) =>
    _dropped.GetMeasurementSnapshot()
      .Where(m => Equals(m.Tags[WorkerMetrics.ReasonTag], WorkerMetrics.ReasonName(reason)))
      .Sum(m => m.Value);

  private static async Task WriteAsync(LogPump pump, OutputStream stream, IEnumerable<string> lines)
  {
    foreach (var line in lines)
    {
      await pump.WriteLineAsync(stream, line, Ct);
    }
  }

  private static IEnumerable<string> Numbers(int from, int count) =>
    Enumerable.Range(from, count).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture));

  [Fact]
  public async Task Full_batch_is_published_without_waiting_for_the_interval()
  {
    await using var pump = CreatePump();

    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 64));

    await _publisher.WaitUntilAsync(b => b.Count == 1, Ct);
    var batch = Assert.Single(_publisher.Batches);
    Assert.Equal(JobId, batch.JobId);
    Assert.Equal(Attempt, batch.Attempt);
    Assert.Equal(0, batch.FirstSeq);
    Assert.Equal(Numbers(1, 64), batch.Lines.Select(l => l.Text));
    Assert.All(batch.Lines, l => Assert.Equal(LogStream.Stdout, l.Stream));
    Assert.False(batch.IsLast);
  }

  [Fact]
  public async Task Partial_batch_waits_for_the_interval_on_the_time_provider()
  {
    await using var pump = CreatePump();
    var writtenAt = _time.GetUtcNow();

    await WriteAsync(pump, OutputStream.Stderr, ["a", "b", "c"]);
    await Task.Delay(NoBatchWindow, Ct);
    Assert.Empty(_publisher.Batches);

    while (_publisher.Batches.Count == 0)
    {
      _time.Advance(TimeSpan.FromMilliseconds(200));
      await Task.Delay(TimeSpan.FromMilliseconds(10), Ct);
    }

    var batch = Assert.Single(_publisher.Batches);
    Assert.Equal(["a", "b", "c"], batch.Lines.Select(l => l.Text));
    Assert.All(batch.Lines, l => Assert.Equal(LogStream.Stderr, l.Stream));
    Assert.All(batch.Lines, l => Assert.Equal(writtenAt, l.Ts));
  }

  [Fact]
  public async Task FirstSeq_is_contiguous_and_the_end_marker_is_the_last_batch()
  {
    await using var pump = CreatePump();

    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 150));
    await pump.FinishAsync();

    var batches = _publisher.Batches;
    Assert.Equal([0L, 64L, 128L, 150L], batches.Select(b => b.FirstSeq));
    Assert.Equal([64, 64, 22, 0], batches.Select(b => b.Lines.Count));
    Assert.Equal([false, false, false, true], batches.Select(b => b.IsLast));
    Assert.Equal(Numbers(1, 150), _publisher.Lines.Select(l => l.Text));
  }

  [Fact]
  public async Task Finish_without_output_publishes_only_the_end_marker()
  {
    await using var pump = CreatePump();

    await pump.FinishAsync();

    var batch = Assert.Single(_publisher.Batches);
    Assert.True(batch.IsLast);
    Assert.Equal(0, batch.FirstSeq);
    Assert.Empty(batch.Lines);
  }

  [Fact]
  public async Task Output_over_the_attempt_limit_ends_with_a_single_truncated_marker()
  {
    await using var pump = CreatePump(o => o.MaxBytesPerAttempt = 1024);
    var line = new string('x', 100);

    await WriteAsync(pump, OutputStream.Stdout, Enumerable.Repeat(line, 20));
    await WriteAsync(pump, OutputStream.Stderr, ["after the limit"]);
    await pump.FinishAsync();

    var texts = _publisher.Lines.Select(l => l.Text).ToList();
    Assert.Equal(11, texts.Count);
    Assert.All(texts.Take(10), t => Assert.Equal(line, t));
    Assert.Equal(LogPump.TruncatedMarker, texts[^1]);
    Assert.True(_publisher.Batches[^1].IsLast);
  }

  [Fact]
  public async Task Lines_that_do_not_fit_the_buffer_are_dropped_and_counted_per_stream()
  {
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    _publisher.SendGate = gate.Task;
    await using var pump = CreatePump(o =>
    {
      o.BatchSize = 1;
      o.BufferCapacity = 16;
    });

    await WriteAsync(pump, OutputStream.Stdout, ["held by the sender"]);
    await _publisher.WaitUntilAsync(b => b.Count == 1, Ct);
    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 16));
    await WriteAsync(pump, OutputStream.Stdout, Numbers(100, 5));
    await WriteAsync(pump, OutputStream.Stderr, Numbers(200, 2));

    gate.SetResult();
    await pump.FinishAsync();

    var lines = _publisher.Lines;
    Assert.Equal(["held by the sender", .. Numbers(1, 16)], lines.Take(17).Select(l => l.Text));
    Assert.Contains(lines, l => l is { Stream: LogStream.Stdout, Text: "[dropped 5 lines]" });
    Assert.Contains(lines, l => l is { Stream: LogStream.Stderr, Text: "[dropped 2 lines]" });
    Assert.DoesNotContain(lines, l => l.Text is "100" or "200");
    Assert.True(_publisher.Batches[^1].IsLast);
    Assert.Equal(7, Dropped(LogDropReason.Buffer));
    Assert.Equal(0, Dropped(LogDropReason.Send));
    Assert.Equal(0, Dropped(LogDropReason.Flush));
  }

  [Fact]
  public async Task Dropped_marker_goes_before_the_next_line_once_there_is_room()
  {
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    _publisher.SendGate = gate.Task;
    await using var pump = CreatePump(o =>
    {
      o.BatchSize = 1;
      o.BufferCapacity = 16;
    });

    await WriteAsync(pump, OutputStream.Stdout, ["held by the sender"]);
    await _publisher.WaitUntilAsync(b => b.Count == 1, Ct);
    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 17));
    gate.SetResult();
    await _publisher.WaitUntilAsync(b => b.Count == 17, Ct);
    await WriteAsync(pump, OutputStream.Stdout, ["next"]);
    await pump.FinishAsync();

    var texts = _publisher.Lines.Select(l => l.Text).ToList();
    Assert.Equal(["[dropped 1 lines]", "next"], texts[^2..]);
  }

  [Fact]
  public async Task Unavailable_stream_does_not_throw_and_finish_returns_at_once()
  {
    _publisher.Behavior = (_, _) => Task.FromResult(false);
    await using var pump = CreatePump();

    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 100));
    await pump.FinishAsync();

    Assert.True(_publisher.Batches[^1].IsLast);
    Assert.Equal(100, Dropped(LogDropReason.Send));
    Assert.Equal(0, Dropped(LogDropReason.Flush));
  }

  [Fact]
  public async Task Lines_never_handed_to_the_stream_before_the_flush_timeout_count_as_flush()
  {
    _publisher.SendGate = new TaskCompletionSource().Task;
    await using var pump = CreatePump(o =>
    {
      o.BatchSize = 10;
      o.FlushTimeout = TimeSpan.FromSeconds(2);
    });
    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 25));
    await _publisher.WaitUntilAsync(b => b.Count == 1, Ct);

    var finish = pump.FinishAsync();
    while (!finish.IsCompleted)
    {
      _time.Advance(TimeSpan.FromMilliseconds(500));
      await Task.Delay(TimeSpan.FromMilliseconds(10), Ct);
    }
    await finish;

    Assert.Equal(25, Dropped(LogDropReason.Flush));
    Assert.Equal(0, Dropped(LogDropReason.Send));
  }

  [Fact]
  public async Task Hanging_stream_bounds_finish_by_the_flush_timeout()
  {
    _publisher.Behavior = (_, ct) => RecordingLogBatchPublisher.HangUntilCanceled(ct);
    await using var pump = CreatePump(o => o.FlushTimeout = TimeSpan.FromSeconds(2));
    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 64));
    await _publisher.WaitUntilAsync(b => b.Count == 1, Ct);
    var started = _time.GetUtcNow();

    var finish = pump.FinishAsync();
    while (!finish.IsCompleted)
    {
      _time.Advance(TimeSpan.FromMilliseconds(500));
      await Task.Delay(TimeSpan.FromMilliseconds(10), Ct);
    }
    await finish;

    Assert.InRange(_time.GetUtcNow() - started, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3));
    Assert.Equal(64, Dropped(LogDropReason.Send) + Dropped(LogDropReason.Flush));
  }

  [Fact]
  public async Task Next_batches_are_sent_before_earlier_ones_are_confirmed()
  {
    var confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    _publisher.Behavior = (_, _) => confirm.Task;
    await using var pump = CreatePump();

    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 64 * 5));

    await _publisher.WaitUntilAsync(b => b.Count == 5, Ct);
    confirm.SetResult(true);
    await pump.FinishAsync();
    Assert.Equal(Numbers(1, 64 * 5), _publisher.Lines.Select(l => l.Text));
    Assert.True(_publisher.Batches[^1].IsLast);
  }

  [Fact]
  public async Task Unconfirmed_batches_are_bounded_by_MaxBatchesInFlight()
  {
    var confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    _publisher.Behavior = (_, _) => confirm.Task;
    await using var pump = CreatePump(o => o.MaxBatchesInFlight = 2);

    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 64 * 5));

    await _publisher.WaitUntilAsync(b => b.Count == 3, Ct);
    await Task.Delay(NoBatchWindow, Ct);
    Assert.Equal(3, _publisher.Batches.Count);

    confirm.SetResult(true);
    await pump.FinishAsync();
    Assert.Equal(Numbers(1, 64 * 5), _publisher.Lines.Select(l => l.Text));
  }

  [Fact]
  public async Task Publisher_that_throws_does_not_break_finish_or_dispose()
  {
    _publisher.SendGate = Task.FromException(new InvalidOperationException("broken publisher"));
    var pump = CreatePump();

    await WriteAsync(pump, OutputStream.Stdout, Numbers(1, 100));
    await pump.FinishAsync();
    await pump.DisposeAsync();

    Assert.NotEmpty(_publisher.Batches);
  }

  [Fact]
  public async Task Dispose_without_finish_publishes_no_end_marker()
  {
    var pump = CreatePump();
    await WriteAsync(pump, OutputStream.Stdout, ["a"]);

    await pump.DisposeAsync();

    Assert.DoesNotContain(_publisher.Batches, b => b.IsLast);
  }
}
