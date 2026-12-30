using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Workers;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Heartbeats;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.UnitTests.Worker.Heartbeats;

public sealed class HeartbeatServiceTests
{
  private const string WorkerId = "worker-7";
  private const string Host = "node-1";
  private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Publishes_at_start_and_then_every_interval_with_the_interval_as_ttl()
  {
    await using var provider = BuildProvider(out var time);
    var harness = await StartHarnessAsync(provider);
    var service = Service(provider);

    await WaitForPublishedAsync(harness, 1);
    time.Advance(Interval - TimeSpan.FromSeconds(1));
    await Task.Delay(100, Ct);
    Assert.Single(Heartbeats(harness));
    time.Advance(TimeSpan.FromSeconds(1));
    await WaitForPublishedAsync(harness, 2);
    time.Advance(Interval);
    await WaitForPublishedAsync(harness, 3);
    await service.StopAsync(Ct);

    var published = harness.Published.Select<WorkerHeartbeat>(Ct).ToList();
    Assert.All(published, p => Assert.Equal(Interval, p.Context.TimeToLive));
    Assert.All(published, p => Assert.Equal((WorkerId, Host), (p.Context.Message.WorkerId, p.Context.Message.Host)));
    Assert.Equal([0, 5, 10], published.Select(p => (int)(p.Context.Message.At - published[0].Context.Message.At).TotalSeconds));
  }

  [Fact]
  public async Task Reports_the_slots_the_limits_and_the_jobs_running_on_the_worker()
  {
    await using var provider = BuildProvider(out var time);
    var harness = await StartHarnessAsync(provider);
    var jobs = provider.GetRequiredService<JobCancellationRegistry>();
    var service = Service(provider);
    var (jobId, neighbourId) = (Guid.CreateVersion7(), Guid.CreateVersion7());

    await WaitForPublishedAsync(harness, 1);
    var running = jobs.TryStart(jobId, 1);
    using var neighbour = jobs.TryStart(neighbourId, 1);
    Assert.NotNull(running);
    time.Advance(Interval);
    await WaitForPublishedAsync(harness, 2);
    running.Dispose();
    time.Advance(Interval);
    await WaitForPublishedAsync(harness, 3);
    await service.StopAsync(Ct);

    var heartbeats = Heartbeats(harness);
    Assert.All(heartbeats, h => Assert.Equal(3, h.Slots));
    Assert.All(heartbeats, h => Assert.Equal(new WorkerLimits(700, 8192, 1000, 4000), h.Limits));
    Assert.Equal([[], [jobId, neighbourId], [neighbourId]], heartbeats.Select(h => h.RunningJobIds ?? []));
  }

  [Fact]
  public async Task A_failed_publish_does_not_stop_the_loop()
  {
    var failing = new FailingPublishFilter(failures: 2);
    await using var provider = BuildProvider(out var time, failing);
    var harness = await StartHarnessAsync(provider);
    var service = Service(provider);

    await WaitUntilAsync(() => failing.Calls == 1);
    time.Advance(Interval);
    await WaitUntilAsync(() => failing.Calls == 2);
    time.Advance(Interval);
    await WaitForPublishedAsync(harness, 1);
    await service.StopAsync(Ct);

    Assert.Equal(3, failing.Calls);
    Assert.False(service.ExecuteTask?.IsFaulted);
  }

  [Fact]
  public async Task Stops_promptly_and_publishes_nothing_after_stop()
  {
    await using var provider = BuildProvider(out var time);
    var harness = await StartHarnessAsync(provider);
    var service = Service(provider);

    await WaitForPublishedAsync(harness, 1);
    await service.StopAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
    time.Advance(Interval * 3);
    await Task.Delay(100, Ct);

    Assert.Single(Heartbeats(harness));
    Assert.True(service.ExecuteTask?.IsCompletedSuccessfully);
  }

  private static HeartbeatService Service(IServiceProvider provider) =>
    provider.GetServices<IHostedService>().OfType<HeartbeatService>().Single();

  private static async Task<ITestHarness> StartHarnessAsync(IServiceProvider provider)
  {
    var harness = provider.GetRequiredService<ITestHarness>();
    await harness.Start();
    return harness;
  }

  private static List<WorkerHeartbeat> Heartbeats(ITestHarness harness) =>
    [.. harness.Published.Select<WorkerHeartbeat>(Ct).Where(p => p.Exception is null).Select(p => p.Context.Message)];

  private static Task WaitForPublishedAsync(ITestHarness harness, int count) =>
    WaitUntilAsync(() => Heartbeats(harness).Count >= count);

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(10));
    while (!condition())
    {
      await Task.Delay(10, timeout.Token);
    }
  }

  private static ServiceProvider BuildProvider(out FakeTimeProvider time, FailingPublishFilter? failing = null)
  {
    time = new FakeTimeProvider();
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Heartbeat:Host"] = Host, ["Worker:Slots"] = "3" })
      .Build();
    return new ServiceCollection()
      .AddSingleton<IConfiguration>(configuration)
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.DisableUsageTelemetry();
        cfg.UsingInMemory((ctx, bus) =>
        {
          if (failing is not null)
          {
            bus.ConfigurePublish(p => p.UseFilter(failing));
          }
          bus.ConfigureEndpoints(ctx);
        });
      })
      .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
      .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
      .AddSingleton(new WorkerIdentity(WorkerId))
      .AddSingleton<TimeProvider>(time)
      .AddJobCancellation()
      .AddWorkerSlots()
      .Configure<AttemptLimitsOptions>(limits => limits.DefaultMemoryMiB = 700)
      .AddWorkerHeartbeat()
      .BuildServiceProvider(validateScopes: true);
  }

  private sealed class FailingPublishFilter(int failures) : IFilter<PublishContext>
  {
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Task Send(PublishContext context, IPipe<PublishContext> next) =>
      Interlocked.Increment(ref _calls) <= failures
        ? throw new InvalidOperationException("The broker is unreachable.")
        : next.Send(context);

    public void Probe(ProbeContext context)
    {
    }
  }
}
