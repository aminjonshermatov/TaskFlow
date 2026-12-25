using TaskFlow.Worker.Cancellation;

namespace TaskFlow.UnitTests.Worker.Cancellation;

public sealed class JobCancellationRegistryTests
{
  [Fact]
  public async Task Cancel_of_the_running_job_cancels_its_token()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    using var running = registry.Start(jobId, 1);
    Assert.Equal(jobId, registry.RunningJobId);

    var wasRunning = await registry.CancelAsync(jobId);

    Assert.True(wasRunning);
    Assert.True(running.IsCanceled);
  }

  [Fact]
  public async Task Cancel_of_another_job_does_not_touch_the_running_one()
  {
    var registry = new JobCancellationRegistry();
    using var running = registry.Start(Guid.CreateVersion7(), 1);

    var wasRunning = await registry.CancelAsync(Guid.CreateVersion7());

    Assert.False(wasRunning);
    Assert.False(running.IsCanceled);
  }

  [Fact]
  public async Task Cancel_of_a_job_that_is_not_running_is_not_remembered()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();

    Assert.False(await registry.CancelAsync(jobId));

    using var running = registry.Start(jobId, 1);
    Assert.False(running.IsCanceled);
  }

  [Fact]
  public async Task Cancel_after_the_job_finished_does_not_throw()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    var running = registry.Start(jobId, 1);
    running.Dispose();

    var wasRunning = await registry.CancelAsync(jobId);

    Assert.False(wasRunning);
    Assert.Null(registry.RunningJobId);
  }

  [Fact]
  public void Second_job_cannot_start_while_one_is_running()
  {
    var registry = new JobCancellationRegistry();
    using var running = registry.Start(Guid.CreateVersion7(), 1);

    Assert.Throws<InvalidOperationException>(() => registry.Start(Guid.CreateVersion7(), 1));
  }

  [Fact]
  public async Task Stop_reaches_only_the_running_attempt_with_the_same_number()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    using var running = registry.Start(jobId, 2);

    Assert.False(await registry.StopAsync(jobId, 1));
    Assert.False(await registry.StopAsync(Guid.CreateVersion7(), 2));
    Assert.False(running.IsStopped);

    Assert.True(await registry.StopAsync(jobId, 2));
    Assert.True(running.IsStopped);
    Assert.False(running.IsCanceled);
  }

  [Fact]
  public async Task Stop_is_not_remembered_for_an_attempt_that_starts_later()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();

    Assert.False(await registry.StopAsync(jobId, 1));

    using var running = registry.Start(jobId, 1);
    Assert.False(running.IsStopped);
  }
}
