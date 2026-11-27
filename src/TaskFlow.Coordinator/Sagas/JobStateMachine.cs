using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

public sealed class JobStateMachine : MassTransitStateMachine<JobState>
{
  private readonly State _scheduled;
  public State Scheduled => _scheduled;

  private readonly State _queued;
  public State Queued => _queued;

  public Event<JobDue> JobDue { get; private set; } = null!;
  public Event<JobStarted> JobStarted { get; private set; } = null!;
  public Event<JobFinished> JobFinished { get; private set; } = null!;

  public JobStateMachine()
  {
    _scheduled = State("scheduled");
    _queued = State("queued");

    InstanceState(x => x.CurrentState);

    Event(() => JobDue, e => { e.CorrelateById(m => m.Message.JobId); });
    Event(() => JobStarted, e => { e.CorrelateById(m => m.Message.JobId); });
    Event(() => JobFinished, e => { e.CorrelateById(m => m.Message.JobId); });

    During(Scheduled,
      When(JobDue)
        .TransitionTo(Queued));
  }
}
