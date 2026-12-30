using System.Diagnostics;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Workers;
using TaskFlow.ServiceDefaults;
using TaskFlow.ServiceDefaults.Tracing;

namespace TaskFlow.UnitTests.ServiceDefaults;

public sealed class JobTagsTests
{
  [Fact]
  public void MessageWithJobIdAndAttempt_TagsBoth()
  {
    var jobId = Guid.CreateVersion7();
    using var activity = new Activity("consume");

    JobTags<RunJob>.Apply(activity, new RunJob(jobId, 3, "echo hi", 10));

    Assert.Equal(jobId.ToString(), activity.GetTagItem(OtelConstants.JobIdTag));
    Assert.Equal(3, activity.GetTagItem(OtelConstants.JobAttemptTag));
  }

  [Fact]
  public void MessageWithJobIdOnly_TagsJobId()
  {
    var jobId = Guid.CreateVersion7();
    using var activity = new Activity("consume");

    JobTags<JobDue>.Apply(activity, new JobDue(jobId));

    Assert.Equal(jobId.ToString(), activity.GetTagItem(OtelConstants.JobIdTag));
    Assert.Null(activity.GetTagItem(OtelConstants.JobAttemptTag));
  }

  [Fact]
  public void MessageWithoutJobId_TagsNothing()
  {
    using var activity = new Activity("consume");

    JobTags<WorkerHeartbeat>.Apply(activity, new WorkerHeartbeat("w", "h", DateTimeOffset.UnixEpoch, 1, [Guid.CreateVersion7()]));

    Assert.Empty(activity.TagObjects);
  }
}
