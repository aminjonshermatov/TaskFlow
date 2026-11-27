
using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Persistence.Entities;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task SimpleHarness()
  {
    await using var provider = new ServiceCollection()
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.AddSagaStateMachine<JobStateMachine, JobState>()
          .InMemoryRepository();
      })
      .BuildServiceProvider(true);

    var harness = await provider.StartTestHarness();
    var stateMachine = harness.GetSagaStateMachineHarness<JobStateMachine, JobState>();

    var jobId = Guid.CreateVersion7();
    harness.AddSagaInstance<JobState>(jobId, jobState => jobState.CurrentState = stateMachine.StateMachine.Scheduled.Name);
    await harness.Bus.Publish(new JobDue(jobId), Ct);
    Assert.True(await harness.Consumed.Any<JobDue>(x => x.Exception is null, Ct));
    Assert.True(await stateMachine.Consumed.Any<JobDue>(x => x.Exception is null, Ct));

    Assert.Equal(jobId, await stateMachine.Exists(jobId, m => m.Queued));
  }
}
