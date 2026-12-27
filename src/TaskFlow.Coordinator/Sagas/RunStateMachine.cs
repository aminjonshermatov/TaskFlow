using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

public sealed partial class RunStateMachine : MassTransitStateMachine<RunState>
{
  private readonly State _running; public State Running => _running;
  private readonly State _succeeded; public State Succeeded => _succeeded;
  private readonly State _failed; public State Failed => _failed;
  private readonly State _canceled; public State Canceled => _canceled;

  public Event<JobCompleted> JobCompleted { get; private set; } = null!;
  public Event<CancelRunRequested> CancelRunRequested { get; private set; } = null!;

  public RunStateMachine(TimeProvider timeProvider, RunMetrics metrics, ILogger<RunStateMachine> logger)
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

    foreach (var state in RunStatus.Terminal.Select(GetState))
    {
      WhenEnter(state, x => x.Then(ctx => metrics.Finished(ctx.Saga.CurrentState, Duration(ctx.Saga))));
    }

    During(Running,
      When(JobCompleted)
        .ThenAsync(ctx => RecordAsync(ctx, timeProvider.GetUtcNow(), logger))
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

  private static async Task RecordAsync(BehaviorContext<RunState, JobCompleted> ctx, DateTimeOffset now, ILogger logger)
  {
    var run = ctx.Saga;
    var completed = run.Tasks.Find(task => task.JobId == ctx.Message.JobId);
    if (completed is null)
    {
      LogUnknownTask(logger, run.CorrelationId, ctx.Message.JobId);
      return;
    }

    if (completed.Status is not null)
    {
      return;
    }

    completed.Status = ctx.Message.Status;
    run.UpdatedAt = now;

    var tasks = run.Tasks.ToDictionary(task => task.JobId);
    var childrenOf = run.Edges.ToLookup(edge => edge.ParentId, edge => edge.ChildId);
    var parentsOf = run.Edges.ToLookup(edge => edge.ChildId, edge => edge.ParentId);
    foreach (var childId in childrenOf[completed.JobId])
    {
      var child = TaskOf(tasks, run, childId);
      if (child.Released || child.Status is not null)
      {
        continue;
      }

      var parents = parentsOf[childId].Select(parentId => TaskOf(tasks, run, parentId).Status).ToList();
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
        await ctx.Publish(new UnblockJob(childId), ctx.CancellationToken);
      }
      else
      {
        await ctx.Publish(new SkipJob(childId), ctx.CancellationToken);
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
      await ctx.Publish(new CancelJobRequested(task.JobId), ctx.CancellationToken);
    }
  }

  private static RunTask TaskOf(Dictionary<Guid, RunTask> tasks, RunState run, Guid jobId) =>
    tasks.TryGetValue(jobId, out var task)
      ? task
      : throw new InvalidOperationException($"Run {run.CorrelationId} has an edge to job {jobId}, which is not one of its tasks.");

  [LoggerMessage(1, LogLevel.Warning, "JobCompleted for job {JobId}, which is not a task of run {RunId}; ignored.")]
  private static partial void LogUnknownTask(ILogger logger, Guid runId, Guid jobId);

  private static TimeSpan Duration(RunState run) =>
    run.FinishedAt is { } finishedAt
      ? finishedAt - run.CreatedAt
      : throw new InvalidOperationException($"Run {run.CorrelationId} entered {run.CurrentState} without FinishedAt.");

  private static bool IsComplete(RunState run) => run.Tasks.TrueForAll(task => task.Status is not null);

  private static void Complete(RunState run, DateTimeOffset now)
  {
    run.FinishedAt = now;
    run.UpdatedAt = now;
  }
}
