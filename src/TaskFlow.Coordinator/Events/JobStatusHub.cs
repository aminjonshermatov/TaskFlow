using System.Threading.Channels;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Coordinator.Events;

internal sealed class JobStatusHub
{
  public const int SubscriptionCapacity = 16;

  private readonly Lock _lock = new();
  private readonly Dictionary<Guid, List<JobStatusSubscription>> _byJob = [];

  public JobStatusSubscription Subscribe(Guid jobId)
  {
    var subscription = new JobStatusSubscription(this, jobId);
    lock (_lock)
    {
      if (!_byJob.TryGetValue(jobId, out var subscriptions))
      {
        subscriptions = [];
        _byJob[jobId] = subscriptions;
      }
      subscriptions.Add(subscription);
    }
    return subscription;
  }

  public int SubscriberCount(Guid jobId)
  {
    lock (_lock)
    {
      return _byJob.TryGetValue(jobId, out var subscriptions) ? subscriptions.Count : 0;
    }
  }

  public void Publish(JobStatusChanged change)
  {
    JobStatusSubscription[] subscriptions;
    lock (_lock)
    {
      if (!_byJob.TryGetValue(change.JobId, out var list))
      {
        return;
      }
      subscriptions = [.. list];
    }

    foreach (var subscription in subscriptions)
    {
      subscription.Deliver(change);
    }
  }

  internal void Unsubscribe(JobStatusSubscription subscription)
  {
    lock (_lock)
    {
      if (_byJob.TryGetValue(subscription.JobId, out var list) && list.Remove(subscription) && list.Count == 0)
      {
        _byJob.Remove(subscription.JobId);
      }
    }
  }
}

internal sealed class JobStatusSubscription(JobStatusHub hub, Guid jobId) : IDisposable
{
  private readonly Channel<JobStatusChanged> _channel = Channel.CreateBounded<JobStatusChanged>(
    new BoundedChannelOptions(JobStatusHub.SubscriptionCapacity)
    {
      FullMode = BoundedChannelFullMode.DropOldest,
      SingleReader = true,
    });
  private int _disposed;

  public Guid JobId { get; } = jobId;

  public ChannelReader<JobStatusChanged> Reader => _channel.Reader;

  internal void Deliver(JobStatusChanged change) => _channel.Writer.TryWrite(change);

  public void Dispose()
  {
    if (Interlocked.Exchange(ref _disposed, 1) == 0)
    {
      hub.Unsubscribe(this);
      _channel.Writer.TryComplete();
    }
  }
}
