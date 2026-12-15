using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

public sealed class JobStateMachine : MassTransitStateMachine<JobState>
{
  private static readonly Uri RunJobUri = new($"queue:{KebabCaseEndpointNameFormatter.Instance.Message<RunJob>()}?bind=false");

  private readonly State _scheduled; public State Scheduled => _scheduled;
  private readonly State _queued; public State Queued => _queued;
  private readonly State _running; public State Running => _running;
  private readonly State _succeeded; public State Succeeded => _succeeded;
  private readonly State _failed; public State Failed => _failed;
  private readonly State _timedOut; public State TimedOut => _timedOut;

  public Event<JobDue> JobDue { get; private set; } = null!;
  public Event<JobStarted> JobStarted { get; private set; } = null!;
  public Event<JobFinished> JobFinished { get; private set; } = null!;

  public JobStateMachine(TimeProvider timeProvider)
  {
    _scheduled = State(JobStatus.Scheduled);
    _queued = State(JobStatus.Queued);
    _running = State(JobStatus.Running);
    _succeeded = State(JobStatus.Succeeded);
    _failed = State(JobStatus.Failed);
    _timedOut = State(JobStatus.TimedOut);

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

    During(Scheduled,
      When(JobDue)
        .Then(ctx =>
        {
          ctx.Saga.CurrentAttempt = 1;
          ctx.Saga.Attempts.Add(new JobAttempt { JobId = ctx.Saga.CorrelationId, Attempt = 1 });
          ctx.Saga.UpdatedAt = timeProvider.GetUtcNow();
        })
        .Send(RunJobUri,
          ctx => new RunJob(ctx.Saga.CorrelationId, ctx.Saga.CurrentAttempt, ctx.Saga.Command, ctx.Saga.TimeoutSeconds))
        .TransitionTo(Queued),

      Ignore(JobStarted),
      Ignore(JobFinished)
    );

    During(Queued,
      When(JobStarted,
        filter => filter.Saga.CurrentAttempt == filter.Message.Attempt)
        .Then(ctx => RecordStart(ctx.Saga, ctx.Message, timeProvider.GetUtcNow()))
        .TransitionTo(Running),

      Ignore(JobDue)
    );

    During(Running, Ignore(JobDue), Ignore(JobStarted));
    During(Succeeded, Failed, TimedOut,
      When(JobStarted, filter => filter.Saga.CurrentAttempt == filter.Message.Attempt)
        .Then(ctx => RecordStart(ctx.Saga, ctx.Message, timeProvider.GetUtcNow())),

      Ignore(JobDue), Ignore(JobFinished)
    );

    During(Queued, Running,
      Finished(JobResult.Succeeded, Succeeded),
      Finished(JobResult.Failed, Failed),
      Finished(JobResult.TimedOut, TimedOut),

      // TODO: M3
      When(JobFinished, filter => filter.Message.Result == JobResult.Canceled)
        .Then(_ => throw new NotImplementedException("will be in M3")),
      When(JobFinished, filter => filter.Message.Result == JobResult.Lost)
        .Then(_ => throw new NotImplementedException("will be in M3"))
    );

    EventActivityBinder<JobState, JobFinished> Finished(JobResult result, State target) =>
      When(JobFinished, ctx => ctx.Saga.CurrentAttempt == ctx.Message.Attempt && ctx.Message.Result == result)
        .Then(ctx => RecordFinish(ctx.Saga, ctx.Message, timeProvider.GetUtcNow()))
        .TransitionTo(target);
  }

  private static void RecordStart(JobState job, JobStarted started, DateTimeOffset now)
  {
    var attempt = CurrentAttempt(job);
    attempt.WorkerId ??= started.WorkerId;
    attempt.StartedAt ??= started.StartedAt;
    job.UpdatedAt = now;
  }

  private static void RecordFinish(JobState job, JobFinished finished, DateTimeOffset now)
  {
    var attempt = CurrentAttempt(job);
    attempt.WorkerId = finished.WorkerId;
    attempt.Result = finished.Result;
    attempt.ExitCode = finished.ExitCode;
    attempt.Error = finished.Error;
    attempt.FinishedAt = finished.FinishedAt;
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
