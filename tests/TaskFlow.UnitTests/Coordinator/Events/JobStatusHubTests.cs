using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Events;

namespace TaskFlow.UnitTests.Coordinator.Events;

public sealed class JobStatusHubTests
{
  private static List<JobStatusChanged> Drain(JobStatusSubscription subscription)
  {
    List<JobStatusChanged> changes = [];
    while (subscription.Reader.TryRead(out var change))
    {
      changes.Add(change);
    }
    return changes;
  }

  [Fact]
  public void Subscriber_gets_only_its_own_job()
  {
    var hub = new JobStatusHub();
    var mine = Guid.CreateVersion7();
    using var subscription = hub.Subscribe(mine);

    hub.Publish(new JobStatusChanged(Guid.CreateVersion7(), "running", 1));
    hub.Publish(new JobStatusChanged(mine, "running", 1));

    Assert.Equal([new JobStatusChanged(mine, "running", 1)], Drain(subscription));
  }

  [Fact]
  public void Every_subscriber_of_a_job_gets_the_change()
  {
    var hub = new JobStatusHub();
    var jobId = Guid.CreateVersion7();
    using var first = hub.Subscribe(jobId);
    using var second = hub.Subscribe(jobId);

    hub.Publish(new JobStatusChanged(jobId, "queued", 1));

    Assert.Single(Drain(first));
    Assert.Single(Drain(second));
  }

  [Fact]
  public void Dispose_unsubscribes_and_completes_the_reader()
  {
    var hub = new JobStatusHub();
    var jobId = Guid.CreateVersion7();
    var subscription = hub.Subscribe(jobId);

    subscription.Dispose();
    subscription.Dispose();
    hub.Publish(new JobStatusChanged(jobId, "running", 1));

    Assert.Equal(0, hub.SubscriberCount(jobId));
    Assert.True(subscription.Reader.Completion.IsCompleted);
  }

  [Fact]
  public void Slow_subscriber_keeps_the_newest_changes()
  {
    var hub = new JobStatusHub();
    var jobId = Guid.CreateVersion7();
    using var subscription = hub.Subscribe(jobId);

    for (var attempt = 1; attempt <= JobStatusHub.SubscriptionCapacity + 5; attempt++)
    {
      hub.Publish(new JobStatusChanged(jobId, "retrying", attempt));
    }

    var changes = Drain(subscription);
    Assert.Equal(JobStatusHub.SubscriptionCapacity, changes.Count);
    Assert.Equal(JobStatusHub.SubscriptionCapacity + 5, changes[^1].Attempt);
  }
}
