using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Cancellation;

internal sealed class JobCancellationRegistry(IOptions<JobCancellationOptions> options, TimeProvider timeProvider)
{
  private readonly JobCancellationOptions _options = options.Value;
  private readonly Lock _lock = new();
  private readonly Dictionary<Guid, DateTimeOffset> _canceled = [];
  private readonly Queue<(Guid JobId, DateTimeOffset ExpiresAt)> _canceledOrder = new();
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

  public RunningJob? TryStart(Guid jobId)
  {
    lock (_lock)
    {
      Prune(timeProvider.GetUtcNow());
      if (_canceled.ContainsKey(jobId))
      {
        return null;
      }

      if (_active is not null)
      {
        throw new InvalidOperationException(
          $"Job {jobId} cannot start while job {_active.JobId} is still running on this worker.");
      }

      var running = new RunningJob(this, jobId);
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
      if (running is null)
      {
        Remember(jobId, timeProvider.GetUtcNow());
        return false;
      }
    }

    await running.CancelAsync();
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

  private void Remember(Guid jobId, DateTimeOffset now)
  {
    Prune(now);
    if (_canceled.ContainsKey(jobId))
    {
      return;
    }

    var expiresAt = now + _options.CanceledJobTtl;
    _canceled.Add(jobId, expiresAt);
    _canceledOrder.Enqueue((jobId, expiresAt));

    while (_canceled.Count > _options.CanceledJobCapacity)
    {
      _canceled.Remove(_canceledOrder.Dequeue().JobId);
    }
  }

  private void Prune(DateTimeOffset now)
  {
    while (_canceledOrder.TryPeek(out var oldest) && oldest.ExpiresAt <= now)
    {
      _canceledOrder.Dequeue();
      _canceled.Remove(oldest.JobId);
    }
  }

  private sealed record ActiveJob(Guid JobId, RunningJob Job);

  internal sealed class RunningJob : IDisposable
  {
    private readonly JobCancellationRegistry _registry;
    private readonly CancellationTokenSource _cts = new();

    public RunningJob(JobCancellationRegistry registry, Guid jobId)
    {
      _registry = registry;
      JobId = jobId;
      Canceled = _cts.Token;
    }

    public Guid JobId { get; }

    public CancellationToken Canceled { get; }

    public bool IsCanceled => Canceled.IsCancellationRequested;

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
    }
  }
}
