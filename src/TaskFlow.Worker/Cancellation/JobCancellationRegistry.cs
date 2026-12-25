namespace TaskFlow.Worker.Cancellation;

internal sealed class JobCancellationRegistry
{
  private readonly Lock _lock = new();
  private ActiveJob? _active;

  public Guid? RunningJobId
  {
    get
    {
      lock (_lock)
      {
        return _active?.JobId;
      }
    }
  }

  public RunningJob Start(Guid jobId, int attempt)
  {
    lock (_lock)
    {
      if (_active is not null)
      {
        throw new InvalidOperationException(
          $"Job {jobId} cannot start while job {_active.JobId} is still running on this worker.");
      }

      var running = new RunningJob(this, jobId, attempt);
      _active = new ActiveJob(jobId, running);
      return running;
    }
  }

  public async Task<bool> CancelAsync(Guid jobId)
  {
    RunningJob? running;
    lock (_lock)
    {
      running = _active?.JobId == jobId ? _active.Job : null;
    }

    if (running is null)
    {
      return false;
    }

    await running.CancelAsync();
    return true;
  }

  public async Task<bool> StopAsync(Guid jobId, int attempt)
  {
    RunningJob? running;
    lock (_lock)
    {
      running = _active?.JobId == jobId && _active.Job.Attempt == attempt ? _active.Job : null;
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
      if (ReferenceEquals(_active?.Job, running))
      {
        _active = null;
      }
    }
  }

  private sealed record ActiveJob(Guid JobId, RunningJob Job);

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
