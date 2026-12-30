using TaskFlow.Worker.Cancellation;

namespace TaskFlow.UnitTests.Worker.Cancellation;

public sealed class JobCancellationRegistryTests
{
  [Fact]
  public async Task Cancel_of_the_running_job_cancels_its_token()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    using var running = Start(registry, jobId, 1);
    Assert.Equal([jobId], registry.RunningJobIds);

    var wasRunning = await registry.CancelAsync(jobId);

    Assert.True(wasRunning);
    Assert.True(running.IsCanceled);
  }

  [Fact]
  public async Task Cancel_of_another_job_does_not_touch_the_running_one()
  {
    var registry = new JobCancellationRegistry();
    using var running = Start(registry, Guid.CreateVersion7(), 1);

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

    using var running = Start(registry, jobId, 1);
    Assert.False(running.IsCanceled);
  }

  [Fact]
  public async Task Cancel_after_the_job_finished_does_not_throw()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    var running = Start(registry, jobId, 1);
    running.Dispose();

    var wasRunning = await registry.CancelAsync(jobId);

    Assert.False(wasRunning);
    Assert.Empty(registry.RunningJobIds);
  }

  [Fact]
  public async Task Attempts_run_side_by_side_and_cancel_reaches_only_its_job()
  {
    var registry = new JobCancellationRegistry();
    var (first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7());
    using var running = Start(registry, first, 1);
    using var neighbour = Start(registry, second, 1);
    Assert.Equal([first, second], registry.RunningJobIds);

    Assert.True(await registry.CancelAsync(first));

    Assert.True(running.IsCanceled);
    Assert.False(neighbour.IsCanceled);
    running.Dispose();
    Assert.Equal([second], registry.RunningJobIds);
  }

  [Fact]
  public void The_same_attempt_cannot_start_twice_until_it_finished()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    var running = Start(registry, jobId, 1);

    Assert.Null(registry.TryStart(jobId, 1));
    Assert.Equal([jobId], registry.RunningJobIds);

    running.Dispose();
    using var again = Start(registry, jobId, 1);
    running.Dispose();
    Assert.Equal([jobId], registry.RunningJobIds);
  }

  [Fact]
  public async Task Two_attempts_of_one_job_are_stopped_apart_and_canceled_together()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    using var hung = Start(registry, jobId, 1);
    using var next = Start(registry, jobId, 2);
    Assert.Equal([jobId], registry.RunningJobIds);

    Assert.True(await registry.StopAsync(jobId, 1));
    Assert.Equal((true, false), (hung.IsStopped, next.IsStopped));

    Assert.True(await registry.CancelAsync(jobId));
    Assert.Equal((true, true), (hung.IsCanceled, next.IsCanceled));
  }

  [Fact]
  public async Task Stop_reaches_only_the_running_attempt_with_the_same_number()
  {
    var registry = new JobCancellationRegistry();
    var jobId = Guid.CreateVersion7();
    using var running = Start(registry, jobId, 2);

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

    using var running = Start(registry, jobId, 1);
    Assert.False(running.IsStopped);
  }

  private static JobCancellationRegistry.RunningJob Start(JobCancellationRegistry registry, Guid jobId, int attempt)
  {
    var running = registry.TryStart(jobId, attempt);
    Assert.NotNull(running);
    return running;
  }
}
