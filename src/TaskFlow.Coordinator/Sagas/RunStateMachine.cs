using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

public sealed class RunStateMachine : MassTransitStateMachine<RunState>
{
  private readonly State _running; public State Running => _running;
  private readonly State _succeeded; public State Succeeded => _succeeded;
  private readonly State _failed; public State Failed => _failed;
  private readonly State _canceled; public State Canceled => _canceled;

  public Event<JobCompleted> JobCompleted { get; private set; } = null!;
  public Event<CancelRunRequested> CancelRunRequested { get; private set; } = null!;

  public RunStateMachine(TimeProvider timeProvider)
  {
    _running = State(RunStatus.Running);
    _succeeded = State(RunStatus.Succeeded);
    _failed = State(RunStatus.Failed);
    _canceled = State(RunStatus.Canceled);

    InstanceState(x => x.CurrentState);

    Event(() => JobCompleted, e =>
    {
      e.CorrelateById(m => m.Message.RunId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => CancelRunRequested, e =>
    {
      e.CorrelateById(m => m.Message.RunId);
      e.OnMissingInstance(m => m.Discard());
    });

    WhenEnterAny(x => x.Publish(ctx => new RunStatusChanged(ctx.Saga.CorrelationId, ctx.Saga.CurrentState)));

    During(Running,
      When(JobCompleted)
        .ThenAsync(ctx => RecordAsync(ctx, timeProvider.GetUtcNow()))
        .If(ctx => IsComplete(ctx.Saga), finished => finished
          .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
          .IfElse(ctx => ctx.Saga.CancelRequestedAt is not null,
            canceled => canceled.TransitionTo(Canceled),
            done => done.IfElse(ctx => ctx.Saga.Tasks.TrueForAll(task => task.Status == JobStatus.Succeeded),
              succeeded => succeeded.TransitionTo(Succeeded),
              failed => failed.TransitionTo(Failed)))),
      When(CancelRunRequested)
        .ThenAsync(ctx => RequestCancelAsync(ctx, timeProvider.GetUtcNow())));

    During(Succeeded, Failed, Canceled, Ignore(JobCompleted), Ignore(CancelRunRequested));
  }

  private static async Task RecordAsync(BehaviorContext<RunState, JobCompleted> ctx, DateTimeOffset now)
  {
    var run = ctx.Saga;
    var completed = run.Tasks.Find(task => task.JobId == ctx.Message.JobId);
    if (completed is null || completed.Status is not null)
    {
      return;
    }

    completed.Status = ctx.Message.Status;
    run.UpdatedAt = now;

    var tasks = run.Tasks.ToDictionary(task => task.JobId);
    foreach (var childId in run.Edges.Where(edge => edge.ParentId == completed.JobId).Select(edge => edge.ChildId))
    {
      var child = tasks[childId];
      if (child.Released || child.Status is not null)
      {
        continue;
      }

      var parents = run.Edges.Where(edge => edge.ChildId == childId).Select(edge => tasks[edge.ParentId].Status).ToList();
      var decision = TriggerRules.Decide(child.TriggerRule, parents);
      if (decision == TriggerDecision.Wait)
      {
        continue;
      }

      child.Released = true;
      if (run.CancelRequestedAt is not null)
      {
        continue;
      }

      if (decision == TriggerDecision.Start)
      {
        await ctx.Publish(new UnblockJob(childId));
      }
      else
      {
        await ctx.Publish(new SkipJob(childId));
      }
    }
  }

  private static async Task RequestCancelAsync(BehaviorContext<RunState, CancelRunRequested> ctx, DateTimeOffset now)
  {
    var run = ctx.Saga;
    if (run.CancelRequestedAt is null)
    {
      run.CancelRequestedAt = now;
      run.UpdatedAt = now;
    }

    foreach (var task in run.Tasks.Where(task => task.Status is null))
    {
      await ctx.Publish(new CancelJobRequested(task.JobId));
    }
  }

  private static bool IsComplete(RunState run) => run.Tasks.TrueForAll(task => task.Status is not null);

  private static void Complete(RunState run, DateTimeOffset now)
  {
    run.FinishedAt = now;
    run.UpdatedAt = now;
  }
}
