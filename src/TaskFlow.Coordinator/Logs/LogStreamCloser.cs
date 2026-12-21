using TaskFlow.Coordinator.Jobs;

namespace TaskFlow.Coordinator.Logs;

internal enum LogStreamEnd
{
  None,
  Completed,
  Timeout,
}

internal sealed class LogStreamCloser(TimeProvider timeProvider, TimeSpan noMarkerTimeout)
{
  private readonly HashSet<int> _markers = [];
  private int _terminalAttempt;
  private long _terminalSince;
  private bool _terminal;

  public string? Status { get; private set; }

  public void OnMarker(int attempt) => _markers.Add(attempt);

  public void OnStatus(string status, int attempt)
  {
    if (_terminal)
    {
      return;
    }

    Status = status;
    if (JobStatus.Terminal.Contains(status))
    {
      _terminal = true;
      _terminalAttempt = attempt;
      _terminalSince = timeProvider.GetTimestamp();
    }
  }

  public LogStreamEnd Decide()
  {
    if (!_terminal)
    {
      return LogStreamEnd.None;
    }

    if (_terminalAttempt == 0 || _markers.Contains(_terminalAttempt))
    {
      return LogStreamEnd.Completed;
    }

    return timeProvider.GetElapsedTime(_terminalSince) >= noMarkerTimeout ? LogStreamEnd.Timeout : LogStreamEnd.None;
  }

  public TimeSpan? UntilTimeout =>
    _terminal && Decide() == LogStreamEnd.None ? noMarkerTimeout - timeProvider.GetElapsedTime(_terminalSince) : null;
}
