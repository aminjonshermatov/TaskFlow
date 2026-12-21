using System.Collections.Immutable;
using System.Threading.Channels;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Coordinator.Events;

internal sealed class JobStatusHub(EventStreamMetrics metrics)
{
  public const int JobSubscriptionCapacity = 16;

  private readonly Lock _lock = new();
  private readonly Dictionary<Guid, ImmutableArray<JobStatusSubscription>> _byJob = [];
  private JobStatusSubscription[] _all = [];

  public JobStatusSubscription Subscribe(Guid jobId)
  {
    var subscription = new JobStatusSubscription(this, jobId, JobSubscriptionCapacity, closeWhenFull: false);
    lock (_lock)
    {
      _byJob[jobId] = _byJob.TryGetValue(jobId, out var subscriptions) ? subscriptions.Add(subscription) : [subscription];
    }
    return subscription;
  }

  public JobStatusSubscription SubscribeAll(int capacity)
  {
    var subscription = new JobStatusSubscription(this, jobId: null, capacity, closeWhenFull: true);
    lock (_lock)
    {
      Volatile.Write(ref _all, [.. _all, subscription]);
    }
    return subscription;
  }

  public int SubscriberCount(Guid jobId)
  {
    lock (_lock)
    {
      return _byJob.TryGetValue(jobId, out var subscriptions) ? subscriptions.Length : 0;
    }
  }

  public int AllSubscriberCount => Volatile.Read(ref _all).Length;

  public void Publish(JobStatusChanged change)
  {
    ImmutableArray<JobStatusSubscription> byJob;
    lock (_lock)
    {
      _byJob.TryGetValue(change.JobId, out byJob);
    }

    if (!byJob.IsDefault)
    {
      foreach (var subscription in byJob)
      {
        subscription.Deliver(change);
      }
    }

    foreach (var subscription in Volatile.Read(ref _all))
    {
      if (!subscription.Deliver(change) && subscription.Close(SubscriptionEnd.TooSlow))
      {
        metrics.SlowDisconnect();
      }
    }
  }

  public int CloseAll()
  {
    List<JobStatusSubscription> subscriptions;
    lock (_lock)
    {
      subscriptions = [.. _all, .. _byJob.Values.SelectMany(s => s)];
    }

    return subscriptions.Count(s => s.Close(SubscriptionEnd.Reset));
  }

  internal void Unsubscribe(JobStatusSubscription subscription)
  {
    lock (_lock)
    {
      if (subscription.JobId is not { } jobId)
      {
        Volatile.Write(ref _all, [.. _all.Where(s => s != subscription)]);
      }
      else if (_byJob.TryGetValue(jobId, out var subscriptions))
      {
        subscriptions = subscriptions.Remove(subscription);
        if (subscriptions.IsEmpty)
        {
          _byJob.Remove(jobId);
        }
        else
        {
          _byJob[jobId] = subscriptions;
        }
      }
    }
  }
}

internal enum SubscriptionEnd
{
  None,
  Disposed,
  TooSlow,
  Reset,
}

internal sealed class JobStatusSubscription : IDisposable
{
  private readonly JobStatusHub _hub;
  private readonly Channel<JobStatusChanged> _channel;
  private int _end;

  internal JobStatusSubscription(JobStatusHub hub, Guid? jobId, int capacity, bool closeWhenFull)
  {
    _hub = hub;
    JobId = jobId;
    _channel = Channel.CreateBounded<JobStatusChanged>(new BoundedChannelOptions(capacity)
    {
      FullMode = closeWhenFull ? BoundedChannelFullMode.Wait : BoundedChannelFullMode.DropOldest,
      SingleReader = true,
    });
  }

  public Guid? JobId { get; }

  public ChannelReader<JobStatusChanged> Reader => _channel.Reader;

  public SubscriptionEnd End => (SubscriptionEnd)Volatile.Read(ref _end);

  internal bool Deliver(JobStatusChanged change) => _channel.Writer.TryWrite(change);

  internal bool Close(SubscriptionEnd reason)
  {
    if (Interlocked.CompareExchange(ref _end, (int)reason, (int)SubscriptionEnd.None) != (int)SubscriptionEnd.None)
    {
      return false;
    }
    _hub.Unsubscribe(this);
    _channel.Writer.TryComplete();
    return true;
  }

  public void Dispose() => Close(SubscriptionEnd.Disposed);
}
