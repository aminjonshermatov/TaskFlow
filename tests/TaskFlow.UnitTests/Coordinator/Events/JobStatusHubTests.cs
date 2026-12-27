using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Events;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.UnitTests.Coordinator.Events;

public sealed class JobStatusHubTests : IDisposable
{
  private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
  private readonly JobStatusHub _hub;
  private readonly MetricCollector<long> _slowDisconnects;

  public JobStatusHubTests()
  {
    var meterFactory = _provider.GetRequiredService<IMeterFactory>();
    _hub = new JobStatusHub(new EventStreamMetrics(meterFactory));
    _slowDisconnects = new MetricCollector<long>(meterFactory, OtelConstants.TaskFlow, EventStreamMetrics.SlowDisconnectsName);
  }

  public void Dispose()
  {
    _slowDisconnects.Dispose();
    _provider.Dispose();
  }

  private static List<JobStatusChanged> Drain(JobStatusSubscription subscription)
  {
    List<JobStatusChanged> changes = [];
    while (subscription.Reader.TryRead(out var update))
    {
      changes.Add(Assert.IsType<JobStatusUpdate>(update).Change);
    }
    return changes;
  }

  private static JobStatusChanged Change(int attempt = 1) => new(Guid.CreateVersion7(), "running", attempt);

  [Fact]
  public void Subscriber_gets_only_its_own_job()
  {
    var mine = Guid.CreateVersion7();
    using var subscription = _hub.Subscribe(mine);

    _hub.Publish(Change());
    _hub.Publish(new JobStatusChanged(mine, "running", 1));

    Assert.Equal([new JobStatusChanged(mine, "running", 1)], Drain(subscription));
  }

  [Fact]
  public void Every_subscriber_of_a_job_gets_the_change()
  {
    var jobId = Guid.CreateVersion7();
    using var first = _hub.Subscribe(jobId);
    using var second = _hub.Subscribe(jobId);

    _hub.Publish(new JobStatusChanged(jobId, "queued", 1));

    Assert.Single(Drain(first));
    Assert.Single(Drain(second));
  }

  [Fact]
  public void Dispose_unsubscribes_and_completes_the_reader()
  {
    var jobId = Guid.CreateVersion7();
    var subscription = _hub.Subscribe(jobId);

    subscription.Dispose();
    subscription.Dispose();
    _hub.Publish(new JobStatusChanged(jobId, "running", 1));

    Assert.Equal(0, _hub.SubscriberCount(jobId));
    Assert.True(subscription.Reader.Completion.IsCompleted);
  }

  [Fact]
  public void Slow_job_subscriber_keeps_the_newest_changes_and_stays_subscribed()
  {
    var jobId = Guid.CreateVersion7();
    using var subscription = _hub.Subscribe(jobId);

    for (var attempt = 1; attempt <= JobStatusHub.JobSubscriptionCapacity + 5; attempt++)
    {
      _hub.Publish(new JobStatusChanged(jobId, "retrying", attempt));
    }

    var changes = Drain(subscription);
    Assert.Equal(JobStatusHub.JobSubscriptionCapacity, changes.Count);
    Assert.Equal(JobStatusHub.JobSubscriptionCapacity + 5, changes[^1].Attempt);
    Assert.Equal(1, _hub.SubscriberCount(jobId));
    Assert.Empty(_slowDisconnects.GetMeasurementSnapshot());
  }

  [Fact]
  public void All_subscribers_get_changes_of_every_job()
  {
    using var first = _hub.SubscribeAll(capacity: 8);
    using var second = _hub.SubscribeAll(capacity: 8);
    using var third = _hub.SubscribeAll(capacity: 8);
    JobStatusChanged[] published = [Change(), Change(), Change()];

    foreach (var change in published)
    {
      _hub.Publish(change);
    }

    Assert.Equal(published, Drain(first));
    Assert.Equal(published, Drain(second));
    Assert.Equal(published, Drain(third));
    Assert.Equal(3, _hub.AllSubscriberCount);
  }

  [Fact]
  public async Task Slow_all_subscriber_is_closed_once_and_the_others_keep_getting_changes()
  {
    using var fast = _hub.SubscribeAll(capacity: 2);
    using var slow = _hub.SubscribeAll(capacity: 2);
    List<JobStatusChanged> fastGot = [];

    for (var i = 1; i <= 5; i++)
    {
      _hub.Publish(Change(i));
      fastGot.AddRange(Drain(fast));
    }

    Assert.Equal([1, 2, 3, 4, 5], fastGot.Select(c => c.Attempt));
    Assert.True(slow.End == SubscriptionEnd.TooSlow);
    Assert.False(fast.End == SubscriptionEnd.TooSlow);
    Assert.Equal(1, _hub.AllSubscriberCount);
    Assert.Equal([1, 2], Drain(slow).Select(c => c.Attempt));
    await slow.Reader.Completion.WaitAsync(TestContext.Current.CancellationToken);
    Assert.Equal(1, Assert.Single(_slowDisconnects.GetMeasurementSnapshot()).Value);
  }

  [Fact]
  public void Disposed_all_subscriber_is_not_counted_as_slow()
  {
    var subscription = _hub.SubscribeAll(capacity: 1);

    subscription.Dispose();
    _hub.Publish(Change());
    _hub.Publish(Change());

    Assert.False(subscription.End == SubscriptionEnd.TooSlow);
    Assert.Equal(0, _hub.AllSubscriberCount);
    Assert.Empty(_slowDisconnects.GetMeasurementSnapshot());
  }

  [Fact]
  public void CloseAll_closes_every_subscription_as_reset_without_counting_slow_clients()
  {
    var jobId = Guid.CreateVersion7();
    using var all = _hub.SubscribeAll(capacity: 8);
    using var job = _hub.Subscribe(jobId);
    using var disposed = _hub.SubscribeAll(capacity: 8);
    disposed.Dispose();

    Assert.Equal(2, _hub.CloseAll());

    Assert.Equal((SubscriptionEnd.Reset, SubscriptionEnd.Reset, SubscriptionEnd.Disposed), (all.End, job.End, disposed.End));
    Assert.True(all.Reader.Completion.IsCompleted);
    Assert.True(job.Reader.Completion.IsCompleted);
    Assert.Equal((0, 0), (_hub.AllSubscriberCount, _hub.SubscriberCount(jobId)));
    Assert.Empty(_slowDisconnects.GetMeasurementSnapshot());
  }

  [Fact]
  public async Task Subscribing_and_disposing_while_publishing_leaves_no_subscribers()
  {
    var ct = TestContext.Current.CancellationToken;
    var jobId = Guid.CreateVersion7();
    using var stop = new CancellationTokenSource();
    var publisher = Task.Run(() =>
    {
      while (!stop.IsCancellationRequested)
      {
        _hub.Publish(new JobStatusChanged(jobId, "running", 1));
      }
    }, ct);

    await Parallel.ForAsync(0, 2_000, ct, (i, _) =>
    {
      using var subscription = i % 2 == 0 ? _hub.SubscribeAll(capacity: 4) : _hub.Subscribe(jobId);
      Drain(subscription);
      return ValueTask.CompletedTask;
    });
    await stop.CancelAsync();
    await publisher;

    Assert.Equal(0, _hub.AllSubscriberCount);
    Assert.Equal(0, _hub.SubscriberCount(jobId));
  }

  [Fact]
  public void Run_status_reaches_only_subscribers_of_all_events()
  {
    var jobId = Guid.CreateVersion7();
    using var mine = _hub.Subscribe(jobId);
    using var all = _hub.SubscribeAll(capacity: 8);
    var change = new RunStatusChanged(Guid.CreateVersion7(), "running");

    _hub.Publish(change);

    Assert.False(mine.Reader.TryRead(out _));
    Assert.True(all.Reader.TryRead(out var update));
    Assert.Equal(change, Assert.IsType<RunStatusUpdate>(update).Change);
  }
}
