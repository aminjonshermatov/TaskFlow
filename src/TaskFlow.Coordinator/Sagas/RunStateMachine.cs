using System.Diagnostics;

using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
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
  public Event<RetryRunTask> RetryRunTask { get; private set; } = null!;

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
    Event(() => RetryRunTask, e =>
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
        .ThenAsync(ctx => RequestCancelAsync(ctx, timeProvider.GetUtcNow())),
      When(RetryRunTask)
        .ThenAsync(ctx => RetryAsync(ctx, timeProvider.GetUtcNow(), logger)));

    During(Failed,
      When(RetryRunTask)
        .ThenAsync(ctx => RetryAsync(ctx, timeProvider.GetUtcNow(), logger))
        .If(ctx => ctx.Saga.FinishedAt is null, reopened => reopened.TransitionTo(Running)));

    During(Succeeded, Failed, Canceled, Ignore(JobCompleted), Ignore(CancelRunRequested));
    During(Succeeded, Canceled, Ignore(RetryRunTask));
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
    var produced = (ctx.Message.Outputs ?? []).ToDictionary(output => output.Name, output => output.ResourceId, StringComparer.Ordinal);
    foreach (var output in run.TaskOutputs.Where(output => output.JobId == completed.JobId))
    {
      output.ResourceId = produced.TryGetValue(output.OutputName, out var resourceId) ? resourceId : null;
    }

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
        await ctx.Publish(new UnblockJob(childId, ParentInputsOf(child, run, tasks, parentsOf)), ctx.CancellationToken);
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

  private static async Task RetryAsync(BehaviorContext<RunState, RetryRunTask> ctx, DateTimeOffset now, ILogger logger)
  {
    var run = ctx.Saga;
    var request = ctx.Message;
    if (run.CancelRequestedAt is not null)
    {
      LogRetryIgnored(logger, run.CorrelationId, request.JobId, "the run is being canceled");
      return;
    }

    var retried = run.Tasks.Find(task => task.JobId == request.JobId);
    if (retried is null)
    {
      LogUnknownTask(logger, run.CorrelationId, request.JobId);
      return;
    }

    if (retried.Status is null || !JobStatus.Retryable.Contains(retried.Status))
    {
      LogRetryIgnored(logger, run.CorrelationId, request.JobId, $"the task is '{retried.Status ?? "not finished"}'");
      return;
    }

    var tasks = run.Tasks.ToDictionary(task => task.JobId);
    var childrenOf = run.Edges.ToLookup(edge => edge.ParentId, edge => edge.ChildId);
    var parentsOf = run.Edges.ToLookup(edge => edge.ChildId, edge => edge.ParentId);

    var reset = DownstreamToReset(retried.JobId, request.Downstream, tasks, run, childrenOf);
    var previous = reset.ToDictionary(task => task.JobId, task => task.Status);

    retried.Status = null;
    foreach (var task in reset)
    {
      task.Status = null;
      task.Released = false;
    }
    var cleared = reset.Select(task => task.JobId).Append(retried.JobId).ToHashSet();
    foreach (var output in run.TaskOutputs.Where(output => cleared.Contains(output.JobId)))
    {
      output.ResourceId = null;
    }

    await ctx.Publish(new RetryJob(retried.JobId, request.Attempt), ctx.CancellationToken);

    foreach (var task in TopologicalOrder(reset, parentsOf))
    {
      var parents = parentsOf[task.JobId].Select(parentId => TaskOf(tasks, run, parentId).Status).ToList();
      switch (TriggerRules.Decide(task.TriggerRule, parents))
      {
        case TriggerDecision.Wait:
          await ctx.Publish(new ResetJob(task.JobId, Start: false), ctx.CancellationToken);
          break;
        case TriggerDecision.Start:
          task.Released = true;
          await ctx.Publish(new ResetJob(task.JobId, Start: true, ParentInputsOf(task, run, tasks, parentsOf)), ctx.CancellationToken);
          break;
        case TriggerDecision.Skip:
          task.Status = previous[task.JobId];
          task.Released = true;
          break;
        default:
          throw new UnreachableException();
      }
    }

    run.FinishedAt = null;
    run.UpdatedAt = now;
  }

  private static List<RunTask> DownstreamToReset(
    Guid retriedId,
    RetryDownstream downstream,
    Dictionary<Guid, RunTask> tasks,
    RunState run,
    ILookup<Guid, Guid> childrenOf)
  {
    List<RunTask> reset = [];
    HashSet<Guid> seen = [];
    Queue<Guid> pending = new(childrenOf[retriedId]);
    while (pending.TryDequeue(out var jobId))
    {
      if (!seen.Add(jobId))
      {
        continue;
      }

      var task = TaskOf(tasks, run, jobId);
      var finished = task.Status is not null;
      if (!finished || (downstream == RetryDownstream.Skipped && task.Status != JobStatus.UpstreamFailed))
      {
        continue;
      }

      reset.Add(task);
      foreach (var childId in childrenOf[jobId])
      {
        pending.Enqueue(childId);
      }
    }
    return reset;
  }

  private static List<RunTask> TopologicalOrder(List<RunTask> tasks, ILookup<Guid, Guid> parentsOf)
  {
    var byId = tasks.ToDictionary(task => task.JobId);
    var waiting = tasks.ToDictionary(
      task => task.JobId,
      task => parentsOf[task.JobId].Count(byId.ContainsKey));
    var childrenOf = tasks
      .SelectMany(task => parentsOf[task.JobId].Where(byId.ContainsKey).Select(parentId => (parentId, task.JobId)))
      .ToLookup(pair => pair.parentId, pair => pair.JobId);

    List<RunTask> order = [];
    Queue<Guid> ready = new(tasks.Where(task => waiting[task.JobId] == 0).Select(task => task.JobId));
    while (ready.TryDequeue(out var jobId))
    {
      order.Add(byId[jobId]);
      foreach (var childId in childrenOf[jobId])
      {
        if (--waiting[childId] == 0)
        {
          ready.Enqueue(childId);
        }
      }
    }
    return order;
  }

  private static List<ParentInput>? ParentInputsOf(
    RunTask child,
    RunState run,
    Dictionary<Guid, RunTask> tasks,
    ILookup<Guid, Guid> parentsOf)
  {
    if (child.ParentOutputs is { Count: 0 })
    {
      return null;
    }

    var outputsOf = run.TaskOutputs.ToLookup(output => output.JobId);
    List<ParentInput> inputs = [];
    foreach (var parentId in parentsOf[child.JobId])
    {
      var parent = TaskOf(tasks, run, parentId);
      if (parent.Status is not { } status)
      {
        continue;
      }
      foreach (var output in outputsOf[parentId].OrderBy(output => output.OutputName, StringComparer.Ordinal))
      {
        if (ParentOutputSelection.Selects(child.ParentOutputs, parent.TaskKey, output.OutputName))
        {
          inputs.Add(new ParentInput(parent.TaskKey, output.OutputName, status, output.ResourceId));
        }
      }
    }
    return inputs.Count > 0 ? inputs : null;
  }

  private static RunTask TaskOf(Dictionary<Guid, RunTask> tasks, RunState run, Guid jobId) =>
    tasks.TryGetValue(jobId, out var task)
      ? task
      : throw new InvalidOperationException($"Run {run.CorrelationId} has an edge to job {jobId}, which is not one of its tasks.");

  [LoggerMessage(1, LogLevel.Warning, "Message for job {JobId}, which is not a task of run {RunId}; ignored.")]
  private static partial void LogUnknownTask(ILogger logger, Guid runId, Guid jobId);

  [LoggerMessage(2, LogLevel.Information, "Retry of task {JobId} in run {RunId} ignored: {Reason}.")]
  private static partial void LogRetryIgnored(ILogger logger, Guid runId, Guid jobId, string reason);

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
