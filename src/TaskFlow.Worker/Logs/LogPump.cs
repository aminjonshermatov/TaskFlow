using System.Text;

using TaskFlow.Contracts.Logs;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;

namespace TaskFlow.Worker.Logs;

internal sealed partial class LogPump : IOutputSink, IAsyncDisposable
{
  public const string TruncatedMarker = "[truncated]";

  private readonly Guid _jobId;
  private readonly int _attempt;
  private readonly ILogBatchPublisher _publisher;
  private readonly LogPumpOptions _options;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger _logger;
  private readonly DateTimeOffset _startedAt;
  private readonly long _startedTimestamp;

  private readonly CancellationTokenSource _abort = new();
  private readonly Task _sender;

  private readonly Lock _lock = new();
  private List<LogLine> _buffer;
  private List<LogLine>? _spare;
  private TaskCompletionSource? _waiter;
  private int _wakeAt = int.MaxValue;
  private readonly Dictionary<LogStream, int> _dropped = new() { [LogStream.Stdout] = 0, [LogStream.Stderr] = 0 };
  private long _bytes;
  private bool _truncated;
  private LogStream? _truncatedMarkerPending;
  private bool _closed;
  private bool _completed;
  private bool _writeEndMarker;

  private int _finishing;
  private int _failedBatches;
  private long _failedLines;
  private long _bufferedLines;
  private long _sentLines;

  private readonly WorkerMetrics _metrics;

  public LogPump(
    Guid jobId,
    int attempt,
    ILogBatchPublisher publisher,
    LogPumpOptions options,
    TimeProvider timeProvider,
    WorkerMetrics metrics,
    ILogger logger)
  {
    _jobId = jobId;
    _attempt = attempt;
    _publisher = publisher;
    _options = options;
    _timeProvider = timeProvider;
    _metrics = metrics;
    _logger = logger;
    _startedAt = timeProvider.GetUtcNow();
    _startedTimestamp = timeProvider.GetTimestamp();
    _buffer = new List<LogLine>(options.BufferCapacity);
    _spare = new List<LogLine>(options.BufferCapacity);
    _sender = Task.Run(() => SendLoopAsync(_abort.Token));
  }

  private static string DroppedMarker(int lines) => $"[dropped {lines} lines]";

  public ValueTask WriteLineAsync(OutputStream stream, string line, CancellationToken ct)
  {
    var logStream = ToLogStream(stream);
    lock (_lock)
    {
      if (_closed)
      {
        return ValueTask.CompletedTask;
      }

      if (!_truncated)
      {
        long size = Encoding.UTF8.GetByteCount(line);
        if (_bytes + size <= _options.MaxBytesPerAttempt)
        {
          _bytes += size;
          if (!TryAppendDroppedMarker(logStream) || !TryAppend(Line(logStream, line)))
          {
            _dropped[logStream]++;
            _metrics.LogLinesDropped(1, LogDropReason.Buffer);
          }
          return ValueTask.CompletedTask;
        }

        _truncated = true;
        _truncatedMarkerPending = logStream;
      }

      if (TryAppendDroppedMarker(logStream) && _truncatedMarkerPending is { } truncatedStream
          && TryAppend(Line(truncatedStream, TruncatedMarker)))
      {
        _truncatedMarkerPending = null;
      }
    }

    return ValueTask.CompletedTask;
  }

  public async Task FinishAsync()
  {
    if (Interlocked.Exchange(ref _finishing, 1) == 1)
    {
      return;
    }

    using var deadline = new CancellationTokenSource(_options.FlushTimeout, _timeProvider);
    var flushTimedOut = false;
    try
    {
      Complete(writeEndMarker: true);
      await _sender.WaitAsync(deadline.Token);
    }
    catch (OperationCanceledException) when (deadline.IsCancellationRequested)
    {
      flushTimedOut = true;
      LogFlushTimedOut(_jobId, _attempt, _options.FlushTimeout);
    }
    finally
    {
      await StopSenderAsync();
    }

    if (flushTimedOut)
    {
      _metrics.LogLinesDropped(_bufferedLines - _sentLines, LogDropReason.Flush);
    }
    if (_failedBatches > 0)
    {
      LogBatchesLost(_jobId, _attempt, _failedBatches);
      _metrics.LogLinesDropped(_failedLines, LogDropReason.Send);
    }
  }

  public async ValueTask DisposeAsync()
  {
    Complete(writeEndMarker: false);
    await StopSenderAsync();
    _abort.Dispose();
  }

  private void Complete(bool writeEndMarker)
  {
    lock (_lock)
    {
      if (_closed)
      {
        return;
      }

      _closed = true;
      _completed = true;
      _writeEndMarker = writeEndMarker;
      if (writeEndMarker)
      {
        foreach (var (stream, dropped) in _dropped)
        {
          if (dropped > 0)
          {
            _buffer.Add(Line(stream, DroppedMarker(dropped)));
            _bufferedLines++;
          }
        }
        if (_truncatedMarkerPending is { } truncatedStream)
        {
          _buffer.Add(Line(truncatedStream, TruncatedMarker));
          _bufferedLines++;
        }
      }
      Wake();
    }
  }

  private async Task StopSenderAsync()
  {
    if (!_abort.IsCancellationRequested)
    {
      await _abort.CancelAsync();
    }

    await _sender;
  }

  private bool TryAppend(LogLine line)
  {
    if (_buffer.Count >= _options.BufferCapacity)
    {
      return false;
    }

    _buffer.Add(line);
    _bufferedLines++;
    if (_buffer.Count >= _wakeAt)
    {
      Wake();
    }
    return true;
  }

  private bool TryAppendDroppedMarker(LogStream stream)
  {
    var dropped = _dropped[stream];
    if (dropped == 0)
    {
      return true;
    }

    if (!TryAppend(Line(stream, DroppedMarker(dropped))))
    {
      return false;
    }

    _dropped[stream] = 0;
    return true;
  }

  private void Wake()
  {
    _waiter?.TrySetResult();
    _waiter = null;
  }

  private async Task SendLoopAsync(CancellationToken abort)
  {
    var inFlight = new Queue<(Task<bool> Confirmation, int Lines)>();
    var batch = new List<LogLine>(_options.BatchSize);
    long batchStartedAt = 0;
    long nextSeq = 0;
    try
    {
      while (true)
      {
        if (batch.Count == 0)
        {
          await WaitForLinesAsync(1, timeout: null, abort);
        }
        else
        {
          var left = _options.BatchInterval - _timeProvider.GetElapsedTime(batchStartedAt);
          if (left > TimeSpan.Zero)
          {
            await WaitForLinesAsync(_options.BatchSize - batch.Count, left, abort);
          }
        }

        var (lines, completed) = Take();
        foreach (var line in lines)
        {
          if (batch.Count == 0)
          {
            batchStartedAt = _timeProvider.GetTimestamp();
          }

          batch.Add(line);
          if (batch.Count == _options.BatchSize)
          {
            nextSeq = await SendBatchAsync(batch, nextSeq, inFlight, abort);
            batch = new List<LogLine>(_options.BatchSize);
          }
        }
        Recycle(lines);

        var intervalPassed = batch.Count > 0 && _timeProvider.GetElapsedTime(batchStartedAt) >= _options.BatchInterval;
        if (batch.Count > 0 && (completed || intervalPassed))
        {
          nextSeq = await SendBatchAsync(batch, nextSeq, inFlight, abort);
          batch = new List<LogLine>(_options.BatchSize);
        }

        if (completed)
        {
          break;
        }
      }

      if (_writeEndMarker)
      {
        await SendAsync(new LogBatch(_jobId, _attempt, nextSeq, [], IsLast: true), inFlight, abort);
      }

      while (inFlight.Count > 0)
      {
        await CountConfirmationAsync(inFlight.Dequeue());
      }
    }
    catch (OperationCanceledException) when (abort.IsCancellationRequested)
    {
    }
    catch (Exception e)
    {
      LogPumpFailed(e, _jobId, _attempt);
    }
  }

  private async Task WaitForLinesAsync(int count, TimeSpan? timeout, CancellationToken abort)
  {
    TaskCompletionSource waiter;
    lock (_lock)
    {
      if (_buffer.Count >= count || _completed)
      {
        return;
      }

      waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
      _waiter = waiter;
      _wakeAt = count;
    }

    try
    {
      if (timeout is { } wait)
      {
        await waiter.Task.WaitAsync(wait, _timeProvider, abort);
      }
      else
      {
        await waiter.Task.WaitAsync(abort);
      }
    }
    catch (TimeoutException)
    {
    }
    finally
    {
      lock (_lock)
      {
        if (ReferenceEquals(_waiter, waiter))
        {
          _waiter = null;
          _wakeAt = int.MaxValue;
        }
      }
    }
  }

  private (List<LogLine> Lines, bool Completed) Take()
  {
    lock (_lock)
    {
      var taken = _buffer;
      _buffer = _spare ?? new List<LogLine>(_options.BufferCapacity);
      _spare = null;
      return (taken, _completed);
    }
  }

  private void Recycle(List<LogLine> lines)
  {
    lines.Clear();
    lock (_lock)
    {
      _spare = lines;
    }
  }

  private async Task<long> SendBatchAsync(
    List<LogLine> lines, long firstSeq, Queue<(Task<bool> Confirmation, int Lines)> inFlight, CancellationToken abort)
  {
    await SendAsync(new LogBatch(_jobId, _attempt, firstSeq, lines), inFlight, abort);
    _sentLines += lines.Count;
    return firstSeq + lines.Count;
  }

  private async Task SendAsync(LogBatch batch, Queue<(Task<bool> Confirmation, int Lines)> inFlight, CancellationToken abort)
  {
    inFlight.Enqueue((await _publisher.SendAsync(batch, abort), batch.Lines.Count));
    while (inFlight.Count > _options.MaxBatchesInFlight || inFlight.TryPeek(out var oldest) && oldest.Confirmation.IsCompleted)
    {
      await CountConfirmationAsync(inFlight.Dequeue());
    }
  }

  private async Task CountConfirmationAsync((Task<bool> Confirmation, int Lines) sent)
  {
    if (!await sent.Confirmation)
    {
      Interlocked.Increment(ref _failedBatches);
      Interlocked.Add(ref _failedLines, sent.Lines);
    }
  }

  private LogLine Line(LogStream stream, string text) =>
    new(stream, _startedAt + _timeProvider.GetElapsedTime(_startedTimestamp), text);

  private static LogStream ToLogStream(OutputStream stream) => stream switch
  {
    OutputStream.Stdout => LogStream.Stdout,
    OutputStream.Stderr => LogStream.Stderr,
    _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, null),
  };

  [LoggerMessage(1, LogLevel.Warning, "Flushing logs of job {JobId} attempt {Attempt} did not finish within {FlushTimeout}; the rest of its output and the end-of-log marker are lost.")]
  private partial void LogFlushTimedOut(Guid jobId, int attempt, TimeSpan flushTimeout);

  [LoggerMessage(3, LogLevel.Error, "Publishing logs of job {JobId} attempt {Attempt} failed unexpectedly; the rest of its output is lost, the job itself is not affected.")]
  private partial void LogPumpFailed(Exception exception, Guid jobId, int attempt);

  [LoggerMessage(2, LogLevel.Warning, "{Count} log batches of job {JobId} attempt {Attempt} were not confirmed by the log stream and are lost.")]
  private partial void LogBatchesLost(Guid jobId, int attempt, int count);
}
