using System.Diagnostics.Metrics;

using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Events;

namespace TaskFlow.Benchmarks;

[MemoryDiagnoser]
public class JobStatusHubBenchmarks
{
  private const int Changes = 1_000;

  private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
  private readonly JobStatusChanged[] _changes;
  private readonly Guid _watchedJob = Guid.CreateVersion7();
  private JobStatusHub _hub = null!;
  private List<JobStatusSubscription> _subscriptions = [];

  public JobStatusHubBenchmarks()
  {
    _changes = [.. Enumerable.Range(0, Changes).Select(i => new JobStatusChanged(i % 10 == 0 ? _watchedJob : Guid.CreateVersion7(), "running", 1))];
  }

  [Params(0, 100, 1_000)]
  public int Connections { get; set; }

  [IterationSetup]
  public void Setup()
  {
    _hub = new JobStatusHub(new EventStreamMetrics(_provider.GetRequiredService<IMeterFactory>()));
    _subscriptions = [.. Enumerable.Range(0, Connections).Select(_ => _hub.SubscribeAll(Changes)), _hub.Subscribe(_watchedJob), _hub.Subscribe(_watchedJob)];
  }

  [IterationCleanup]
  public void Cleanup()
  {
    foreach (var subscription in _subscriptions)
    {
      subscription.Dispose();
    }
  }

  [Benchmark(OperationsPerInvoke = Changes)]
  public void Publish()
  {
    foreach (var change in _changes)
    {
      _hub.Publish(change);
    }
  }
}
