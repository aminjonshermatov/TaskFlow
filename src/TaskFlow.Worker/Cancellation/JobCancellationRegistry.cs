namespace TaskFlow.Worker.Cancellation;

internal sealed class JobCancellationRegistry
{
  private readonly Lock _lock = new();
  private readonly OrderedDictionary<(Guid JobId, int Attempt), RunningJob> _running = [];

  public IReadOnlyList<Guid> RunningJobIds
  {
    get
    {
      lock (_lock)
      {
        return [.. _running.Keys.Select(key => key.JobId).Distinct()];
      }
    }
  }

  public RunningJob? TryStart(Guid jobId, int attempt)
  {
    lock (_lock)
    {
      if (_running.ContainsKey((jobId, attempt)))
      {
        return null;
      }

      var running = new RunningJob(this, jobId, attempt);
      _running.Add((jobId, attempt), running);
      return running;
    }
  }

  public async Task<bool> CancelAsync(Guid jobId)
  {
    List<RunningJob> attempts;
    lock (_lock)
    {
      attempts = [.. _running.Values.Where(running => running.JobId == jobId)];
    }

    await Task.WhenAll(attempts.Select(running => running.CancelAsync()));
    return attempts.Count > 0;
  }

  public async Task<bool> StopAsync(Guid jobId, int attempt)
  {
    RunningJob? running;
    lock (_lock)
    {
      running = _running.GetValueOrDefault((jobId, attempt));
    }

    if (running is null)
    {
      return false;
    }

    await running.StopAsync();
    return true;
  }

  private void Finish(RunningJob running)
  {
    lock (_lock)
    {
      var key = (running.JobId, running.Attempt);
      if (ReferenceEquals(_running.GetValueOrDefault(key), running))
      {
        _running.Remove(key);
      }
    }
  }

  internal sealed class RunningJob : IDisposable
  {
    private readonly JobCancellationRegistry _registry;
    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationTokenSource _stop = new();

    public RunningJob(JobCancellationRegistry registry, Guid jobId, int attempt)
    {
      _registry = registry;
      JobId = jobId;
      Attempt = attempt;
      Canceled = _cts.Token;
      Stopped = _stop.Token;
    }

    public Guid JobId { get; }

    public int Attempt { get; }

    public CancellationToken Canceled { get; }

    public CancellationToken Stopped { get; }

    public bool IsCanceled => Canceled.IsCancellationRequested;

    public bool IsStopped => Stopped.IsCancellationRequested;

    internal async Task StopAsync()
    {
      try
      {
        await _stop.CancelAsync();
      }
      catch (ObjectDisposedException)
      {
      }
    }

    internal async Task CancelAsync()
    {
      try
      {
        await _cts.CancelAsync();
      }
      catch (ObjectDisposedException)
      {
      }
    }

    public void Dispose()
    {
      _registry.Finish(this);
      _cts.Dispose();
      _stop.Dispose();
    }
  }
}
