using Microsoft.Extensions.Time.Testing;

using TaskFlow.Worker.Cancellation;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Cancellation;

public sealed class JobCancellationRegistryTests
{
  private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

  private readonly FakeTimeProvider _time = new();

  private JobCancellationRegistry CreateRegistry(int capacity = 100) =>
    new(MsOptions.Create(new JobCancellationOptions { CanceledJobTtl = Ttl, CanceledJobCapacity = capacity }), _time);

  [Fact]
  public async Task Cancel_of_the_running_job_cancels_its_token()
  {
    var registry = CreateRegistry();
    var jobId = Guid.CreateVersion7();
    using var running = registry.TryStart(jobId);
    Assert.NotNull(running);
    Assert.Equal(jobId, registry.RunningJobId);

    var wasRunning = await registry.CancelAsync(jobId);

    Assert.True(wasRunning);
    Assert.True(running.IsCanceled);
  }

  [Fact]
  public async Task Cancel_of_another_job_does_not_touch_the_running_one()
  {
    var registry = CreateRegistry();
    using var running = registry.TryStart(Guid.CreateVersion7());
    Assert.NotNull(running);

    var wasRunning = await registry.CancelAsync(Guid.CreateVersion7());

    Assert.False(wasRunning);
    Assert.False(running.IsCanceled);
  }

  [Fact]
  public async Task Job_canceled_before_start_does_not_start()
  {
    var registry = CreateRegistry();
    var jobId = Guid.CreateVersion7();

    Assert.False(await registry.CancelAsync(jobId));

    Assert.Null(registry.TryStart(jobId));
    Assert.Null(registry.RunningJobId);
  }

  [Fact]
  public async Task Remembered_cancel_expires_after_the_ttl()
  {
    var registry = CreateRegistry();
    var jobId = Guid.CreateVersion7();
    await registry.CancelAsync(jobId);

    _time.Advance(Ttl - TimeSpan.FromSeconds(1));
    Assert.Null(registry.TryStart(jobId));

    _time.Advance(TimeSpan.FromSeconds(1));
    using var running = registry.TryStart(jobId);
    Assert.NotNull(running);
  }

  [Fact]
  public async Task Capacity_evicts_the_oldest_remembered_cancel()
  {
    var registry = CreateRegistry(capacity: 2);
    Guid[] jobIds = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];
    foreach (var jobId in jobIds)
    {
      await registry.CancelAsync(jobId);
    }

    Assert.Null(registry.TryStart(jobIds[1]));
    Assert.Null(registry.TryStart(jobIds[2]));
    using var running = registry.TryStart(jobIds[0]);
    Assert.NotNull(running);
  }

  [Fact]
  public async Task Repeated_cancel_does_not_extend_the_ttl()
  {
    var registry = CreateRegistry();
    var jobId = Guid.CreateVersion7();
    await registry.CancelAsync(jobId);
    _time.Advance(Ttl / 2);
    await registry.CancelAsync(jobId);

    _time.Advance(Ttl / 2);

    using var running = registry.TryStart(jobId);
    Assert.NotNull(running);
  }

  [Fact]
  public async Task Cancel_after_the_job_finished_is_remembered_and_does_not_throw()
  {
    var registry = CreateRegistry();
    var jobId = Guid.CreateVersion7();
    var running = registry.TryStart(jobId);
    Assert.NotNull(running);
    running.Dispose();

    var wasRunning = await registry.CancelAsync(jobId);

    Assert.False(wasRunning);
    Assert.Null(registry.RunningJobId);
    Assert.Null(registry.TryStart(jobId));
  }

  [Fact]
  public void Second_job_cannot_start_while_one_is_running()
  {
    var registry = CreateRegistry();
    using var running = registry.TryStart(Guid.CreateVersion7());

    Assert.Throws<InvalidOperationException>(() => registry.TryStart(Guid.CreateVersion7()));
  }

  [Fact]
  public async Task Concurrent_start_and_cancel_never_lose_the_cancel()
  {
    const int Iterations = 5_000;
    var registry = new JobCancellationRegistry(
      MsOptions.Create(new JobCancellationOptions { CanceledJobTtl = Ttl, CanceledJobCapacity = Iterations }),
      TimeProvider.System);
    var ct = TestContext.Current.CancellationToken;

    for (var i = 0; i < Iterations; i++)
    {
      var jobId = Guid.CreateVersion7();
      using var barrier = new Barrier(2);

      var start = Task.Run(() =>
      {
        barrier.SignalAndWait(ct);
        return registry.TryStart(jobId);
      }, ct);
      var cancel = Task.Run(async () =>
      {
        barrier.SignalAndWait(ct);
        await registry.CancelAsync(jobId);
      }, ct);

      await Task.WhenAll(start, cancel);
      using var running = await start;
      Assert.True(running is null || running.IsCanceled, $"Cancel was lost in iteration {i}.");
    }
  }
}
