using MassTransit;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Contracts.Runs;
using TaskFlow.Contracts.Terminals;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Monitoring;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

public sealed class JobStateMachine : MassTransitStateMachine<JobState>
{
  private static readonly Uri RunJobUri = new($"queue:{KebabCaseEndpointNameFormatter.Instance.Message<RunJob>()}?bind=false");

  private readonly State _scheduled; public State Scheduled => _scheduled;
  private readonly State _queued; public State Queued => _queued;
  private readonly State _running; public State Running => _running;
  private readonly State _retrying; public State Retrying => _retrying;
  private readonly State _succeeded; public State Succeeded => _succeeded;
  private readonly State _failed; public State Failed => _failed;
  private readonly State _timedOut; public State TimedOut => _timedOut;
  private readonly State _outOfMemory; public State OutOfMemory => _outOfMemory;
  private readonly State _lost; public State Lost => _lost;
  private readonly State _canceled; public State Canceled => _canceled;
  private readonly State _blocked; public State Blocked => _blocked;
  private readonly State _upstreamFailed; public State UpstreamFailed => _upstreamFailed;

  public Event<JobDue> JobDue { get; private set; } = null!;
  public Event<JobStarted> JobStarted { get; private set; } = null!;
  public Event<JobFinished> JobFinished { get; private set; } = null!;
  public Event<AttemptLost> AttemptLost { get; private set; } = null!;
  public Event<AttemptOverdue> AttemptOverdue { get; private set; } = null!;
  public Event<AttemptStarting> AttemptStarting { get; private set; } = null!;
  public Event<AttemptTerminalOpened> AttemptTerminalOpened { get; private set; } = null!;
  public Event<AttemptSandboxReleased> AttemptSandboxReleased { get; private set; } = null!;
  public Event<AttemptPauseChanged> AttemptPauseChanged { get; private set; } = null!;
  public Event<CancelJobRequested> CancelJobRequested { get; private set; } = null!;
  public Event<UnblockJob> UnblockJob { get; private set; } = null!;
  public Event<SkipJob> SkipJob { get; private set; } = null!;
  public Event<RetryJob> RetryJob { get; private set; } = null!;
  public Event<ResetJob> ResetJob { get; private set; } = null!;

  public JobStateMachine(TimeProvider timeProvider, JobMetrics metrics, IOptions<StateGaugesOptions> stateGauges)
  {
    var overdueGrace = stateGauges.Value.StuckRunningGrace;

    _scheduled = State(JobStatus.Scheduled);
    _queued = State(JobStatus.Queued);
    _running = State(JobStatus.Running);
    _retrying = State(JobStatus.Retrying);
    _succeeded = State(JobStatus.Succeeded);
    _failed = State(JobStatus.Failed);
    _timedOut = State(JobStatus.TimedOut);
    _outOfMemory = State(JobStatus.OutOfMemory);
    _lost = State(JobStatus.Lost);
    _canceled = State(JobStatus.Canceled);
    _blocked = State(JobStatus.Blocked);
    _upstreamFailed = State(JobStatus.UpstreamFailed);

    InstanceState(x => x.CurrentState);

    Event(() => JobDue, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => JobStarted, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => JobFinished, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => AttemptLost, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => AttemptOverdue, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => AttemptStarting, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.ExecuteAsync(ctx =>
        ctx.RespondAsync(new AttemptStartDecision(ctx.Message.JobId, ctx.Message.Attempt, AttemptStartVerdict.Stale))));
    });
    Event(() => AttemptTerminalOpened, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => AttemptSandboxReleased, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => AttemptPauseChanged, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => CancelJobRequested, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => UnblockJob, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => SkipJob, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => RetryJob, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });
    Event(() => ResetJob, e =>
    {
      e.CorrelateById(m => m.Message.JobId);
      e.OnMissingInstance(m => m.Discard());
    });

    State[] terminal = [.. JobStatus.Terminal.Select(GetState)];
    State[] retryable = [.. JobStatus.Retryable.Select(GetState)];
    State[] notRetryable = [.. JobStatus.All.Except(JobStatus.Retryable).Select(GetState)];
    State[] notTerminal = [.. JobStatus.All.Except(JobStatus.Terminal).Select(GetState)];

    WhenEnterAny(x => x.Publish(ctx =>
      new JobStatusChanged(ctx.Saga.CorrelationId, ctx.Saga.CurrentState, ctx.Saga.CurrentAttempt, ctx.Saga.RunId, ctx.Saga.Reopens)));

    foreach (var state in terminal)
    {
      WhenEnter(state, x => x
        .Then(ctx => metrics.Finished(ctx.Saga.CurrentState))
        .If(ctx => ctx.Saga.RunId is not null, completed => completed
          .ThenAsync(async ctx =>
          {
            var outputs = ctx.Saga.Outputs.Count > 0
              ? await ResourcesOf(ctx).ReadyOutputsAsync(ctx.Saga, ctx.CancellationToken)
              : [];
            await ctx.Publish(
              new JobCompleted(ctx.Saga.RunId!.Value, ctx.Saga.CorrelationId, ctx.Saga.CurrentState, outputs.Count > 0 ? outputs : null),
              ctx.CancellationToken);
          })));
    }

    During(Blocked,
      When(UnblockJob)
        .Then(ctx =>
        {
          ReplaceParentInputs(ctx.Saga, ctx.Message.Inputs);
          Unblock(ctx.Saga, timeProvider.GetUtcNow());
        })
        .TransitionTo(Scheduled),
      When(SkipJob)
        .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
        .TransitionTo(UpstreamFailed),
      When(CancelJobRequested)
        .Then(ctx => CancelPending(ctx.Saga, timeProvider.GetUtcNow()))
        .TransitionTo(Canceled),
      Ignore(JobDue), Ignore(JobStarted), Ignore(JobFinished), Ignore(AttemptLost), Ignore(AttemptOverdue));

    During([Scheduled, Queued, Running, Retrying, .. terminal], Ignore(UnblockJob), Ignore(SkipJob));

    During(retryable,
      ReleaseHeld(When(RetryJob, ctx => IsCurrent(ctx.Saga, ctx.Message.Attempt)))
        .Then(ctx =>
        {
          metrics.ManualRetry(ctx.Saga.CurrentState);
          Retry(ctx.Saga, timeProvider.GetUtcNow());
        })
        .TransitionTo(Retrying));
    During(notRetryable, Ignore(RetryJob));

    During(terminal,
      ReleaseHeld(When(ResetJob))
        .Then(ctx =>
        {
          ReplaceParentInputs(ctx.Saga, ctx.Message.Start ? ctx.Message.Inputs : null);
          Reset(ctx.Saga, ctx.Message.Start, timeProvider.GetUtcNow());
        })
        .IfElse(ctx => ctx.Message.Start,
          start => start.TransitionTo(Scheduled),
          block => block.TransitionTo(Blocked)));
    During(notTerminal, Ignore(ResetJob));

    During(Scheduled, Retrying,
      When(JobDue)
        .Then(ctx => IssueNextAttempt(ctx.Saga, timeProvider.GetUtcNow()))
        .If(ctx => ctx.Saga.Outputs.Count > 0, expire => expire
          .ThenAsync(ctx => ResourcesOf(ctx).ExpireEarlierOutputsAsync(ctx.Saga, ctx.CancellationToken)))
        .Send(RunJobUri,
          ctx => new RunJob(
            ctx.Saga.CorrelationId,
            ctx.Saga.CurrentAttempt,
            ctx.Saga.Command,
            ctx.Saga.TimeoutSeconds,
            HasResources(ctx.Saga),
            ctx.Saga.Params.Count == 0 ? null : ctx.Saga.Params,
            ctx.Saga.MemoryMiB,
            ctx.Saga.CpuMillis,
            HoldOf(ctx.Saga)),
          (ctx, send) => send.TrySetPriority((byte)ctx.Saga.Priority))
        .TransitionTo(Queued)
    );

    DuringAny(
      When(AttemptStarting)
        .ThenAsync(async ctx =>
        {
          var verdict = DecideStart(ctx.Saga, ctx.Message, Queued);
          var resources = verdict == AttemptStartVerdict.Start && HasResources(ctx.Saga)
            ? await ResourcesOf(ctx).PrepareAttemptAsync(ctx.Saga, ctx.CancellationToken)
            : AttemptResources.None;
          await ctx.RespondAsync(new AttemptStartDecision(
            ctx.Message.JobId,
            ctx.Message.Attempt,
            verdict,
            resources.Inputs.Count > 0 ? resources.Inputs : null,
            resources.Outputs.Count > 0 ? resources.Outputs : null,
            resources.Missing.Count > 0 ? resources.Missing : null));
        }));

    DuringAny(
      When(AttemptTerminalOpened)
        .Then(ctx => RecordTerminal(ctx.Saga, ctx.Message)));

    DuringAny(
      When(AttemptSandboxReleased)
        .Then(ctx => RecordRelease(ctx.Saga, ctx.Message))
        .Publish(ctx => StatusOf(ctx.Saga)),
      When(AttemptPauseChanged)
        .Then(ctx => RecordPause(ctx.Saga, ctx.Message))
        .Publish(ctx => StatusOf(ctx.Saga)));

    During(Scheduled, Ignore(JobStarted), Ignore(JobFinished), Ignore(AttemptLost), Ignore(AttemptOverdue));

    During(Queued,
      RepeatCancelIfRequested(StartedCurrent())
        .TransitionTo(Running)
    );

    During(Running,
      RepeatCancelIfRequested(StartedCurrent())
    );

    During([Retrying, .. terminal],
      StartedCurrent()
    );

    During(Scheduled, Retrying,
      When(CancelJobRequested)
        .Then(ctx => CancelPending(ctx.Saga, timeProvider.GetUtcNow()))
        .TransitionTo(Canceled)
    );

    During(Queued, Running,
      When(CancelJobRequested)
        .Then(ctx => RequestCancel(ctx.Saga, timeProvider.GetUtcNow()))
        .Publish(ctx => new CancelJob(ctx.Saga.CorrelationId))
    );

    During(Queued, Running, Ignore(JobDue));
    During(Queued, Ignore(AttemptOverdue));

    During(Running,
      RetryOrComplete(
        When(AttemptOverdue, ctx => IsCurrent(ctx.Saga, ctx.Message.Attempt)
            && IsOverdue(CurrentAttempt(ctx.Saga), ctx.Saga.TimeoutSeconds, timeProvider.GetUtcNow(), overdueGrace))
          .Then(ctx =>
          {
            RecordOverdue(CurrentAttempt(ctx.Saga));
            metrics.AttemptOverdue();
          })
          .Publish(ctx => new StopAttempt(ctx.Saga.CorrelationId, ctx.Message.Attempt)),
        RetryOn.Lost, Lost)
    );
    During(Retrying, Ignore(JobFinished), Ignore(AttemptLost), Ignore(AttemptOverdue));
    During(terminal, Ignore(JobDue), Ignore(JobFinished), Ignore(AttemptLost), Ignore(AttemptOverdue), Ignore(CancelJobRequested));

    During(Queued, Running,
      FinishedWith(JobResult.Succeeded)
        .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
        .TransitionTo(Succeeded),
      RetryOrComplete(FinishedWith(JobResult.Failed), RetryOn.Failed, Failed),
      RetryOrComplete(FinishedWith(JobResult.TimedOut), RetryOn.TimedOut, TimedOut),
      FinishedWith(JobResult.OutOfMemory)
        .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
        .IfElse(ctx => ctx.Saga.CancelRequestedAt is not null,
          canceled => canceled.TransitionTo(Canceled),
          notCanceled => notCanceled.TransitionTo(OutOfMemory)),
      RetryOrComplete(
        When(AttemptLost, ctx => IsCurrent(ctx.Saga, ctx.Message.Attempt))
          .Then(ctx => RecordLost(CurrentAttempt(ctx.Saga), ctx.Message)),
        RetryOn.Lost, Lost),
      FinishedWith(JobResult.Canceled)
        .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
        .TransitionTo(Canceled),
      When(JobFinished, ctx => ctx.Message.Result == JobResult.Lost)
        .Then(ctx => throw new InvalidOperationException(
          $"Worker '{ctx.Message.WorkerId}' sent JobFinished(Lost) for job {ctx.Message.JobId}; workers report lost attempts only via AttemptLost"))
    );

    EventActivityBinder<JobState, T> ReleaseHeld<T>(EventActivityBinder<JobState, T> binder)
      where T : class =>
      binder.If(ctx => ctx.Saga.Attempts.Find(a => IsCurrent(ctx.Saga, a.Attempt))?.IsSandboxHeld(timeProvider.GetUtcNow()) is true,
        held => held.Publish(ctx => new ReleaseSandbox(ctx.Saga.CorrelationId, ctx.Saga.CurrentAttempt)));

    EventActivityBinder<JobState, JobStarted> StartedCurrent() =>
      When(JobStarted, ctx => IsCurrent(ctx.Saga, ctx.Message.Attempt))
        .Then(ctx => RecordStart(ctx.Saga, ctx.Message, timeProvider.GetUtcNow(), metrics));

    static EventActivityBinder<JobState, T> RepeatCancelIfRequested<T>(EventActivityBinder<JobState, T> binder)
      where T : class =>
      binder.If(ctx => ctx.Saga.CancelRequestedAt is not null,
        cancel => cancel.Publish(ctx => new CancelJob(ctx.Saga.CorrelationId)));

    EventActivityBinder<JobState, JobFinished> FinishedWith(JobResult result) =>
      When(JobFinished, ctx => IsCurrent(ctx.Saga, ctx.Message.Attempt) && ctx.Message.Result == result)
        .Then(ctx => RecordFinish(CurrentAttempt(ctx.Saga), ctx.Message))
        .If(ctx => ctx.Saga.Outputs.Count > 0, outputs => outputs
          .ThenAsync(ctx => ResourcesOf(ctx).CompleteOutputsAsync(ctx.Saga, ctx.Message, ctx.CancellationToken)));

    EventActivityBinder<JobState, T> RetryOrComplete<T>(EventActivityBinder<JobState, T> binder, RetryOn reason, State terminalState)
      where T : class =>
      binder.IfElse(ctx => ctx.Saga.CancelRequestedAt is not null,
        canceled => canceled
          .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
          .TransitionTo(Canceled),
        notCanceled => notCanceled.IfElse(ctx => CanRetry(ctx.Saga, reason),
          retry => retry
            .Then(ctx => ScheduleRetry(ctx.Saga, timeProvider.GetUtcNow()))
            .TransitionTo(Retrying),
          complete => complete
            .Then(ctx => Complete(ctx.Saga, timeProvider.GetUtcNow()))
            .TransitionTo(terminalState)));
  }

  private static bool IsCurrent(JobState job, int attempt) => job.CurrentAttempt == attempt;

  private static bool HasResources(JobState job) => job.Inputs.Count > 0 || job.Outputs.Count > 0;

  private static IJobResources ResourcesOf(ConsumeContext context) => context.GetServiceOrCreateInstance<IJobResources>();

  private static AttemptStartVerdict DecideStart(JobState job, AttemptStarting request, State queued)
  {
    if (job.CurrentState != queued.Name || !IsCurrent(job, request.Attempt))
    {
      return AttemptStartVerdict.Stale;
    }

    if (job.CancelRequestedAt is not null)
    {
      return AttemptStartVerdict.Canceled;
    }

    var attempt = CurrentAttempt(job);
    if (attempt.WorkerId is not null && attempt.WorkerId != request.WorkerId)
    {
      return AttemptStartVerdict.Stale;
    }

    attempt.WorkerId = request.WorkerId;
    return AttemptStartVerdict.Start;
  }

  private static JobStatusChanged StatusOf(JobState job) =>
    new(job.CorrelationId, job.CurrentState, job.CurrentAttempt, job.RunId, job.Reopens);

  private static bool IsOverdue(JobAttempt attempt, int timeoutSeconds, DateTimeOffset now, TimeSpan grace) =>
    attempt.Result is null
    && attempt.StartedAt is { } startedAt
    && startedAt + TimeSpan.FromSeconds(timeoutSeconds + (attempt.PauseRevision > 0 ? JobLimits.PauseSecondsMax : 0)) + grace < now;

  private static bool CanRetry(JobState job, RetryOn reason) =>
    job.RetryOn.HasFlag(reason) && job.CurrentAttempt < job.AttemptLimit;

  private static SandboxHold? HoldOf(JobState job)
  {
    if (job.HoldMinutes is not { } minutes)
    {
      return null;
    }
    List<JobResult> results = [JobResult.OutOfMemory];
    if (!CanRetry(job, RetryOn.Failed))
    {
      results.Add(JobResult.Failed);
    }
    if (!CanRetry(job, RetryOn.TimedOut))
    {
      results.Add(JobResult.TimedOut);
    }
    return new SandboxHold(minutes, results);
  }

  private static void IssueNextAttempt(JobState job, DateTimeOffset now)
  {
    job.CurrentAttempt += 1;
    job.Attempts.Add(new JobAttempt { JobId = job.CorrelationId, Attempt = job.CurrentAttempt });
    job.UpdatedAt = now;
  }

  private static void RecordStart(JobState job, JobStarted started, DateTimeOffset now, JobMetrics metrics)
  {
    var attempt = CurrentAttempt(job);
    attempt.WorkerId ??= started.WorkerId;
    attempt.MemoryMiB ??= started.MemoryMiB;
    attempt.CpuMillis ??= started.CpuMillis;
    if (attempt.StartedAt is null)
    {
      attempt.StartedAt = started.StartedAt;
      if (attempt.Attempt == 1)
      {
        metrics.ScheduleLag(started.StartedAt - job.StartAt);
      }
    }
    job.UpdatedAt = now;
  }

  private static void RecordTerminal(JobState job, AttemptTerminalOpened opened)
  {
    if (job.Attempts.Find(attempt => attempt.Attempt == opened.Attempt) is { } attempt)
    {
      attempt.TerminalOpenedAt ??= opened.OpenedAt;
    }
  }

  private static void RecordRelease(JobState job, AttemptSandboxReleased released)
  {
    if (job.Attempts.Find(attempt => attempt.Attempt == released.Attempt) is { } attempt)
    {
      attempt.SandboxReleasedAt ??= released.ReleasedAt;
    }
  }

  private static void RecordPause(JobState job, AttemptPauseChanged change)
  {
    if (job.Attempts.Find(attempt => attempt.Attempt == change.Attempt) is { } attempt && change.Revision > attempt.PauseRevision)
    {
      attempt.PauseRevision = change.Revision;
      attempt.PausedSeconds = change.PausedSeconds;
      (attempt.PausedAt, attempt.PausedUntil) = attempt.Result is null ? (change.PausedAt, change.PausedUntil) : (null, null);
    }
  }

  private static void ClearPause(JobAttempt attempt) => (attempt.PausedAt, attempt.PausedUntil) = (null, null);

  private static void RecordFinish(JobAttempt attempt, JobFinished finished)
  {
    attempt.WorkerId = finished.WorkerId;
    attempt.Result = finished.Result;
    attempt.ExitCode = finished.ExitCode;
    attempt.Error = finished.Error;
    attempt.FinishedAt = finished.FinishedAt;
    attempt.SandboxHeldUntil = finished.SandboxHeldUntil;
    attempt.SandboxHoldRefused = finished.SandboxHoldRefused;
    ClearPause(attempt);
  }

  private static void RecordLost(JobAttempt attempt, AttemptLost lost)
  {
    attempt.Result = JobResult.Lost;
    attempt.Error = $"attempt lost: redelivered to worker '{lost.ReportedBy}'";
    ClearPause(attempt);
  }

  private static void RecordOverdue(JobAttempt attempt)
  {
    attempt.Result = JobResult.Lost;
    attempt.Error = "attempt overdue: no result within timeout + grace";
    ClearPause(attempt);
  }

  private static void ReplaceParentInputs(JobState job, IReadOnlyList<ParentInput>? inputs)
  {
    var wanted = (inputs ?? []).ToDictionary(input => (input.ParentKey, input.Output));
    var next = job.Inputs.Count == 0 ? 0 : job.Inputs.Max(existing => existing.Ordinal) + 1;
    job.Inputs.RemoveAll(input => input.ParentKey is not null && !wanted.ContainsKey((input.ParentKey, input.OutputName!)));
    foreach (var (key, input) in wanted)
    {
      var row = job.Inputs.Find(existing => existing.ParentKey == key.ParentKey && existing.OutputName == key.Output);
      if (row is null)
      {
        row = new JobInput { JobId = job.CorrelationId, Ordinal = next++ };
        job.Inputs.Add(row);
      }
      row.Path = ParentInput.DirectoryOf(input.ParentKey);
      row.ResourceId = input.ResourceId;
      row.ParentKey = input.ParentKey;
      row.OutputName = input.Output;
      row.ParentStatus = input.ParentStatus;
    }
  }

  private static void Unblock(JobState job, DateTimeOffset now)
  {
    job.DueAt = job.StartAt > now ? job.StartAt : now;
    job.UpdatedAt = now;
  }

  private static void Retry(JobState job, DateTimeOffset now)
  {
    job.AttemptLimit = job.CurrentAttempt + 1;
    job.Reopens += 1;
    job.FinishedAt = null;
    job.DueAt = now;
    job.UpdatedAt = now;
  }

  private static void Reset(JobState job, bool start, DateTimeOffset now)
  {
    job.AttemptLimit = job.CurrentAttempt + job.MaxAttempts;
    job.Reopens += 1;
    job.FinishedAt = null;
    job.CancelRequestedAt = null;
    job.DueAt = start ? (job.StartAt > now ? job.StartAt : now) : null;
    job.UpdatedAt = now;
  }

  private static void ScheduleRetry(JobState job, DateTimeOffset now)
  {
    job.DueAt = now + TimeSpan.FromSeconds(job.BackoffSeconds);
    job.UpdatedAt = now;
  }

  private static void CancelPending(JobState job, DateTimeOffset now)
  {
    job.DueAt = null;
    Complete(job, now);
  }

  private static void RequestCancel(JobState job, DateTimeOffset now)
  {
    if (job.CancelRequestedAt is null)
    {
      job.CancelRequestedAt = now;
      job.UpdatedAt = now;
    }
  }

  private static void Complete(JobState job, DateTimeOffset now)
  {
    job.FinishedAt = now;
    job.UpdatedAt = now;
  }

  private static JobAttempt CurrentAttempt(JobState job)
  {
    var attempt = job.Attempts.Find(a => a.Attempt == job.CurrentAttempt);
    if (attempt is null)
    {
      attempt = new JobAttempt { JobId = job.CorrelationId, Attempt = job.CurrentAttempt };
      job.Attempts.Add(attempt);
    }
    return attempt;
  }
}
