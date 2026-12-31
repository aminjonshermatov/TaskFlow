namespace TaskFlow.ServiceDefaults.Messaging;

public sealed class SessionLiveness(TimeSpan keepAliveInterval, TimeSpan silenceTimeout, TimeProvider timeProvider)
{
  private long _lastHeard = timeProvider.GetTimestamp();

  public void Heard() => Volatile.Write(ref _lastHeard, timeProvider.GetTimestamp());

  public async Task WaitForSilenceAsync(CancellationToken ct)
  {
    while (true)
    {
      var left = silenceTimeout - timeProvider.GetElapsedTime(Volatile.Read(ref _lastHeard));
      if (left <= TimeSpan.Zero)
      {
        return;
      }
      await Task.Delay(left, timeProvider, ct);
    }
  }

  public async Task SendKeepAlivesAsync(Func<CancellationToken, Task> send, CancellationToken ct)
  {
    using var timer = new PeriodicTimer(keepAliveInterval, timeProvider);
    while (await timer.WaitForNextTickAsync(ct))
    {
      try
      {
        await send(ct);
      }
      catch (Exception) when (!ct.IsCancellationRequested)
      {
      }
    }
  }
}
