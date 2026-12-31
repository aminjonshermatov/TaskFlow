using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Execution.Pauses;

internal sealed partial class PausableAttempt : IAsyncDisposable
{
  public static readonly TimeSpan MaxPaused = TimeSpan.FromSeconds(JobLimits.PauseSecondsMax);

  private readonly ProcessRunRequest _request;
  private readonly JobCgroup _cgroup;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger _logger;
  private readonly Action<PausableAttempt> _onEnded;
  private readonly SemaphoreSlim _gate = new(1, 1);
  private readonly CancellationTokenSource _timeout;

  private TimeSpan _timeLeft;
  private TimeSpan _paused;
  private long _changedAt;
  private int _revision;
  private CancellationTokenSource? _autoResume;
  private bool _closed;

  public PausableAttempt(
    ProcessRunRequest request, JobCgroup cgroup, TimeProvider timeProvider, ILogger logger, Action<PausableAttempt> onEnded)
  {
    _request = request;
    _cgroup = cgroup;
    _timeProvider = timeProvider;
    _logger = logger;
    _onEnded = onEnded;
    _timeLeft = request.Timeout;
    _changedAt = timeProvider.GetTimestamp();
    _timeout = new CancellationTokenSource(request.Timeout, timeProvider);
    TimedOut = _timeout.Token;
  }

  public CancellationToken TimedOut { get; }

  private bool IsPaused => _autoResume is not null;

  public async Task<bool> PauseAsync()
  {
    AttemptPauseChanged change;
    await _gate.WaitAsync();
    try
    {
      var pauseLeft = MaxPaused - _paused;
      var timeLeft = _timeLeft - _timeProvider.GetElapsedTime(_changedAt);
      if (_closed || IsPaused || pauseLeft <= TimeSpan.Zero || timeLeft <= TimeSpan.Zero)
      {
        return false;
      }

      _timeout.CancelAfter(Timeout.InfiniteTimeSpan);
      if (_timeout.IsCancellationRequested)
      {
        return false;
      }
      try
      {
        await _cgroup.FreezeCommandAsync(CancellationToken.None);
      }
      catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
      {
        LogNotFrozen(exception, _request.JobId, _request.Attempt);
        _timeout.CancelAfter(timeLeft);
        return false;
      }

      _timeLeft = timeLeft;
      _changedAt = _timeProvider.GetTimestamp();
      _autoResume = new CancellationTokenSource();
      _ = ResumeAfterAsync(pauseLeft, _autoResume.Token);
      var now = _timeProvider.GetUtcNow();
      change = Change(now, now + pauseLeft);
      LogPaused(_request.JobId, _request.Attempt, now + pauseLeft);
    }
    finally
    {
      _gate.Release();
    }
    await ReportAsync(change);
    return true;
  }

  public Task<bool> ResumeAsync() => ResumeAsync(CancellationToken.None);

  private async Task<bool> ResumeAsync(CancellationToken stale)
  {
    AttemptPauseChanged change;
    await _gate.WaitAsync(CancellationToken.None);
    try
    {
      if (_closed || !IsPaused || stale.IsCancellationRequested)
      {
        return false;
      }

      try
      {
        await _cgroup.ThawCommandAsync(CancellationToken.None);
      }
      catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
      {
        LogNotThawed(exception, _request.JobId, _request.Attempt);
        return false;
      }

      _paused += _timeProvider.GetElapsedTime(_changedAt);
      _changedAt = _timeProvider.GetTimestamp();
      _timeout.CancelAfter(_timeLeft);
      StopAutoResume();
      change = Change(pausedAt: null, pausedUntil: null);
      LogResumed(_request.JobId, _request.Attempt, _paused);
    }
    finally
    {
      _gate.Release();
    }
    await ReportAsync(change);
    return true;
  }

  public async Task CloseAsync()
  {
    await _gate.WaitAsync();
    try
    {
      _closed = true;
      StopAutoResume();
    }
    finally
    {
      _gate.Release();
    }
  }

  public async ValueTask DisposeAsync()
  {
    _onEnded(this);
    await CloseAsync();
    _timeout.Dispose();
  }

  private void StopAutoResume()
  {
    _autoResume?.Cancel();
    _autoResume?.Dispose();
    _autoResume = null;
  }

  private AttemptPauseChanged Change(DateTimeOffset? pausedAt, DateTimeOffset? pausedUntil) =>
    new(_request.JobId, _request.Attempt, ++_revision, pausedAt, pausedUntil, (int)Math.Ceiling(_paused.TotalSeconds));

  private async Task ResumeAfterAsync(TimeSpan delay, CancellationToken ct)
  {
    try
    {
      await Task.Delay(delay, _timeProvider, ct);
    }
    catch (OperationCanceledException)
    {
      return;
    }
    await ResumeAsync(stale: ct);
  }

  private async Task ReportAsync(AttemptPauseChanged change)
  {
    if (_request.PauseChanged is { } report)
    {
      await report(change);
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Job {JobId} attempt {Attempt}: the command is paused until {Until}.")]
  private partial void LogPaused(Guid jobId, int attempt, DateTimeOffset until);

  [LoggerMessage(2, LogLevel.Information, "Job {JobId} attempt {Attempt}: the command goes on, paused for {Paused} in total.")]
  private partial void LogResumed(Guid jobId, int attempt, TimeSpan paused);

  [LoggerMessage(3, LogLevel.Warning, "Job {JobId} attempt {Attempt}: the command was not paused.")]
  private partial void LogNotFrozen(Exception exception, Guid jobId, int attempt);

  [LoggerMessage(4, LogLevel.Error, "Job {JobId} attempt {Attempt}: the command stays paused.")]
  private partial void LogNotThawed(Exception exception, Guid jobId, int attempt);
}
