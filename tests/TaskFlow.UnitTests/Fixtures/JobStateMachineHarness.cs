using System.Diagnostics.Metrics;

using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Persistence.Entities;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Fixtures;

public sealed class JobStateMachineHarness : IAsyncDisposable
{
  private readonly ServiceProvider _provider;

  private JobStateMachineHarness(ServiceProvider provider, ITestHarness harness, FakeTimeProvider time)
  {
    _provider = provider;
    Harness = harness;
    Time = time;
    Saga = harness.GetSagaStateMachineHarness<JobStateMachine, JobState>();
  }

  public ITestHarness Harness { get; }

  public ISagaStateMachineTestHarness<JobStateMachine, JobState> Saga { get; }

  public JobStateMachine Machine => Saga.StateMachine;
  public FakeTimeProvider Time { get; }

  public static async Task<JobStateMachineHarness> StartAsync(IJobResources? resources = null)
  {
    var time = new FakeTimeProvider();
    var services = new ServiceCollection();
    if (resources is not null)
    {
      services.AddSingleton(resources);
    }
    var provider = services
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.DisableUsageTelemetry();
        cfg.AddSagaStateMachine<JobStateMachine, JobState>()
          .InMemoryRepository();
      })
      .AddSingleton<TimeProvider>(time)
      .AddMetrics()
      .AddJobMetrics()
      .BuildServiceProvider(validateScopes: true);

    try
    {
      var harness = await provider.StartTestHarness();
      return new JobStateMachineHarness(provider, harness, time);
    }
    catch
    {
      await provider.DisposeAsync();
      throw;
    }
  }

  public IMeterFactory Meters => _provider.GetRequiredService<IMeterFactory>();

  public void Seed(Guid jobId, Action<JobState>? configure = null)
  {
    Harness.AddSagaInstance(jobId, configure);
  }

  public async ValueTask DisposeAsync()
  {
    await _provider.DisposeAsync();
  }
}
