using MassTransit;

using Microsoft.Extensions.Options;

using RabbitMQ.Client;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Logs;
using TaskFlow.Worker.Messaging;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed partial class RunJobConsumer(
  IProcessRunner runner,
  ILogPumpFactory logPumps,
  WorkerIdentity worker,
  TimeProvider timeProvider,
  WorkerMetrics metrics,
  WorkerShutdownSignal shutdown,
  IConnectionWatcher connectionWatcher,
  JobCancellationRegistry cancellations,
  IAttemptStartCheck startCheck,
  IOptions<JobCancellationOptions> cancellationOptions,
  IOptions<AttemptLimitsOptions> limitsOptions,
  IBus bus,
  ILogger<RunJobConsumer> logger) : IConsumer<RunJob>
{
  public const string WorkerShutdownError = "worker_shutdown";
  public const string CanceledBeforeStartError = "Canceled before start.";

  private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(5);

  public async Task Consume(ConsumeContext<RunJob> ctx)
  {
    var job = ctx.Message;
    var ct = ctx.CancellationToken;

    using var scope = logger.BeginScope(new Dictionary<string, object>
    {
      ["JobId"] = job.JobId,
      ["Attempt"] = job.Attempt,
      ["WorkerId"] = worker.Id,
    });

    if (ctx.ReceiveContext.Redelivered)
    {
      LogRedeliveredAttemptLost();
      await ctx.Publish(new AttemptLost(job.JobId, job.Attempt, worker.Id), ct);
      metrics.AttemptLost();
      return;
    }

    using var running = cancellations.TryStart(job.JobId, job.Attempt);
    if (running is null)
    {
      LogDuplicateAttempt();
      return;
    }

    var (check, decision) = await CheckStartAsync(job, running, ct);
    if (check == StartCheck.Unanswered)
    {
      LogUnansweredWithResources();
      await ctx.Publish(new AttemptLost(job.JobId, job.Attempt, worker.Id), ct);
      metrics.AttemptLost();
      return;
    }

    if (check == StartCheck.Stale)
    {
      LogStaleAttempt();
      return;
    }

    if (check == StartCheck.Canceled || running.IsCanceled)
    {
      LogCanceledBeforeStart();
      await FinishWithoutRunAsync(ctx, JobResult.Canceled, CanceledBeforeStartError);
      return;
    }

    if (check == StartCheck.ShuttingDown)
    {
      LogShutdownBeforeStart();
      await FinishWithoutRunAsync(ctx, JobResult.Failed, WorkerShutdownError);
      return;
    }

    var limits = limitsOptions.Value.For(job);
    if (limitsOptions.Value.ProblemOf(limits) is { } limitsProblem)
    {
      LogLimitsTooHigh(limitsProblem);
      await FinishWithoutRunAsync(ctx, JobResult.Failed, limitsProblem);
      return;
    }

    using var busy = metrics.Busy();
    using var fence = connectionWatcher.Watch(ctx.ReceiveContext);

    var inputs = decision?.Inputs ?? [];
    async Task StartedAsync()
    {
      await ctx.Publish(
        new JobStarted(job.JobId, job.Attempt, worker.Id, timeProvider.GetUtcNow(), limits.MemoryMiB, limits.CpuMillis),
        ct);
      LogJobStarted();
    }
    if (inputs.Count == 0)
    {
      await StartedAsync();
    }

    var request = new ProcessRunRequest(
      job.JobId,
      job.Attempt,
      job.Command,
      TimeSpan.FromSeconds(job.TimeoutSeconds),
      limits)
    {
      Inputs = inputs,
      Outputs = decision?.Outputs ?? [],
      Missing = decision?.Missing ?? [],
      Params = job.Params ?? ProcessRunRequest.NoParams,
      Hold = job.Hold,
      PauseChanged = ReportPauseAsync,
      BeforeStart = inputs.Count > 0 ? StartedAsync : null,
    };
    using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(shutdown.JobDeadline, running.Canceled);
    using var killCts = CancellationTokenSource.CreateLinkedTokenSource(ct, fence.Lost, running.Stopped);
    await using var logs = logPumps.Start(job.JobId, job.Attempt);
    var runStartedAt = timeProvider.GetTimestamp();
    var result = await runner.RunAsync(request, logs, stopCts.Token, killCts.Token);
    await using var sandbox = result.Sandbox;
    var runDuration = timeProvider.GetElapsedTime(runStartedAt);

    if (result is { InputsError: { } conflict, InputsConflict: true })
    {
      LogInputsConflict(conflict);
      await logs.FinishAsync();
      await ctx.Publish(
        new JobFinished(job.JobId, job.Attempt, worker.Id, JobResult.Failed, ExitCode: null, conflict, timeProvider.GetUtcNow()),
        CancellationToken.None);
      return;
    }

    if (result.InputsError is not null)
    {
      LogInputsNotDownloaded(result.InputsError);
      await ctx.Publish(new AttemptLost(job.JobId, job.Attempt, worker.Id), CancellationToken.None);
      metrics.AttemptLost();
      return;
    }

    if (fence.IsLost)
    {
      var reason = fence.Reason;
      LogFenced(result.Result, fence.TrippedBy, reason?.Initiator, reason?.ReplyText);
      return;
    }

    if (running.IsStopped)
    {
      LogStoppedAsOverdue(result.Result);
      return;
    }

    if (result.Result == JobResult.Canceled)
    {
      if (running.IsCanceled)
      {
        LogStoppedByCancel();
      }
      else if (shutdown.JobDeadline.IsCancellationRequested)
      {
        LogStoppedByShutdown();
        result = result with { Result = JobResult.Failed, Error = WorkerShutdownError };
      }
    }

    metrics.Duration(runDuration, result.Result);
    await logs.FinishAsync();
    var held = running.IsCanceled ? null : sandbox;
    await ctx.Publish(
      new JobFinished(
        job.JobId,
        job.Attempt,
        worker.Id,
        result.Result,
        result.ExitCode,
        result.Error,
        timeProvider.GetUtcNow(),
        result.Outputs,
        held?.Until,
        result.HoldRefused),
      CancellationToken.None);
    held?.Keep(connectionWatcher.Watch(ctx.ReceiveContext), () => ReportReleasedAsync(job));
    LogJobFinished(result.Result, result.ExitCode);
  }

  private async Task<(StartCheck Check, AttemptStartDecision? Decision)> CheckStartAsync(
    RunJob job, JobCancellationRegistry.RunningJob running, CancellationToken ct)
  {
    using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct, running.Canceled, shutdown.JobDeadline);
    try
    {
      var decision = await startCheck.CheckAsync(job.JobId, job.Attempt, wait.Token);
      if (decision is null)
      {
        metrics.StartCheckTimedOut();
        if (job.UsesResources)
        {
          return (StartCheck.Unanswered, null);
        }
        LogStartCheckTimedOut(cancellationOptions.Value.StartCheckTimeout);
        return (StartCheck.Start, null);
      }

      metrics.StartCheck(decision.Verdict);
      var check = decision.Verdict switch
      {
        AttemptStartVerdict.Start => StartCheck.Start,
        AttemptStartVerdict.Canceled => StartCheck.Canceled,
        _ => StartCheck.Stale,
      };
      return (check, decision);
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
      return (running.IsCanceled ? StartCheck.Canceled : StartCheck.ShuttingDown, null);
    }
  }

  private async Task ReportReleasedAsync(RunJob job)
  {
    try
    {
      using var timeout = new CancellationTokenSource(ReportTimeout, timeProvider);
      await bus.Publish(new AttemptSandboxReleased(job.JobId, job.Attempt, timeProvider.GetUtcNow()), timeout.Token);
    }
    catch (Exception exception)
    {
      LogReleaseNotReported(exception, job.JobId, job.Attempt);
    }
  }

  private async Task ReportPauseAsync(AttemptPauseChanged change)
  {
    try
    {
      using var timeout = new CancellationTokenSource(ReportTimeout, timeProvider);
      await bus.Publish(change, timeout.Token);
    }
    catch (Exception exception)
    {
      LogPauseNotReported(exception, change.JobId, change.Attempt, change.Revision);
    }
  }

  private async Task FinishWithoutRunAsync(ConsumeContext<RunJob> ctx, JobResult result, string error)
  {
    var job = ctx.Message;
    await using (var endOfLogs = logPumps.Start(job.JobId, job.Attempt))
    {
      await endOfLogs.FinishAsync();
    }
    await ctx.Publish(
      new JobFinished(job.JobId, job.Attempt, worker.Id, result, ExitCode: null, error, timeProvider.GetUtcNow()),
      CancellationToken.None);
  }

  private enum StartCheck
  {
    Start,
    Canceled,
    Stale,
    ShuttingDown,
    Unanswered,
  }

  [LoggerMessage(1, LogLevel.Information, "Job attempt started.")]
  private partial void LogJobStarted();

  [LoggerMessage(2, LogLevel.Information, "Job attempt finished: {Result}, exit code {ExitCode}.")]
  private partial void LogJobFinished(JobResult result, int? exitCode);

  [LoggerMessage(3, LogLevel.Warning, "RunJob was redelivered; the attempt is reported as lost and not executed.")]
  private partial void LogRedeliveredAttemptLost();

  [LoggerMessage(4, LogLevel.Warning, "Job attempt stopped because the worker is shutting down.")]
  private partial void LogStoppedByShutdown();

  [LoggerMessage(6, LogLevel.Information, "RunJob arrived for a job that was already canceled; the attempt is reported as canceled and not executed.")]
  private partial void LogCanceledBeforeStart();

  [LoggerMessage(7, LogLevel.Information, "Job attempt stopped because the job was canceled.")]
  private partial void LogStoppedByCancel();

  [LoggerMessage(8, LogLevel.Warning, "Job attempt stopped by StopAttempt ({Result}): the coordinator marked it lost as overdue, so JobFinished is not published.")]
  private partial void LogStoppedAsOverdue(JobResult result);

  [LoggerMessage(9, LogLevel.Information, "RunJob is stale: the saga gave this attempt to another worker or moved on; nothing is executed or published.")]
  private partial void LogStaleAttempt();

  [LoggerMessage(10, LogLevel.Warning, "No answer to the start check within {Timeout}; the attempt starts without it.")]
  private partial void LogStartCheckTimedOut(TimeSpan timeout);

  [LoggerMessage(11, LogLevel.Warning, "The worker is shutting down before the attempt started; it is reported as worker shutdown and not executed.")]
  private partial void LogShutdownBeforeStart();

  [LoggerMessage(12, LogLevel.Warning, "No answer to the start check and the job uses resources, so there are no URLs for them; the attempt is reported as lost and not executed.")]
  private partial void LogUnansweredWithResources();

  [LoggerMessage(14, LogLevel.Warning, "The inputs of the attempt conflict ({Reason}); the attempt failed and the command was not run.")]
  private partial void LogInputsConflict(string reason);

  [LoggerMessage(13, LogLevel.Warning, "The inputs of the attempt were not downloaded ({Reason}); the attempt is reported as lost and the command was not run.")]
  private partial void LogInputsNotDownloaded(string reason);

  [LoggerMessage(16, LogLevel.Warning, "The attempt is reported as failed and the command was not run: {Problem}")]
  private partial void LogLimitsTooHigh(string problem);

  [LoggerMessage(15, LogLevel.Warning, "RunJob is a duplicate: this attempt is already on this worker; nothing is executed or published.")]
  private partial void LogDuplicateAttempt();

  [LoggerMessage(18, LogLevel.Warning, "Job {JobId} attempt {Attempt}: the coordinator was not told about pause change {Revision}.")]
  private partial void LogPauseNotReported(Exception exception, Guid jobId, int attempt, int revision);

  [LoggerMessage(17, LogLevel.Warning, "Job {JobId} attempt {Attempt}: the held sandbox is removed, but the coordinator was not told.")]
  private partial void LogReleaseNotReported(Exception exception, Guid jobId, int attempt);

  [LoggerMessage(5, LogLevel.Warning, "Connection to RabbitMQ lost during the attempt ({Result}); noticed by {Signal}, closed by {Initiator}: {CloseReason}. The attempt was killed, JobFinished is not published and RunJob is not acked.")]
  private partial void LogFenced(JobResult result, FenceSignal signal, ShutdownInitiator? initiator, string? closeReason);
}
