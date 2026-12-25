using MassTransit;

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
  ILogger<RunJobConsumer> logger) : IConsumer<RunJob>
{
  public const string WorkerShutdownError = "worker_shutdown";
  public const string CanceledBeforeStartError = "Canceled before start.";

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

    var running = cancellations.TryStart(job.JobId, job.Attempt);
    if (running is null)
    {
      LogCanceledBeforeStart();
      await using (var endOfLogs = logPumps.Start(job.JobId, job.Attempt))
      {
        await endOfLogs.FinishAsync();
      }
      await ctx.Publish(
        new JobFinished(
          job.JobId,
          job.Attempt,
          worker.Id,
          JobResult.Canceled,
          ExitCode: null,
          CanceledBeforeStartError,
          timeProvider.GetUtcNow()),
        ct);
      return;
    }

    using var _ = running;
    using var busy = metrics.Busy();
    using var fence = connectionWatcher.Watch(ctx.ReceiveContext);

    await ctx.Publish(
      new JobStarted(job.JobId, job.Attempt, worker.Id, timeProvider.GetUtcNow()),
      ct);
    LogJobStarted();

    var request = new ProcessRunRequest(
      job.JobId,
      job.Attempt,
      job.Command,
      TimeSpan.FromSeconds(job.TimeoutSeconds));
    using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(shutdown.JobDeadline, running.Canceled);
    using var killCts = CancellationTokenSource.CreateLinkedTokenSource(ct, fence.Lost, running.Stopped);
    await using var logs = logPumps.Start(job.JobId, job.Attempt);
    var runStartedAt = timeProvider.GetTimestamp();
    var result = await runner.RunAsync(request, logs, stopCts.Token, killCts.Token);
    var runDuration = timeProvider.GetElapsedTime(runStartedAt);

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
    await ctx.Publish(
      new JobFinished(
        job.JobId,
        job.Attempt,
        worker.Id,
        result.Result,
        result.ExitCode,
        result.Error,
        timeProvider.GetUtcNow()),
      CancellationToken.None);
    LogJobFinished(result.Result, result.ExitCode);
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

  [LoggerMessage(5, LogLevel.Warning, "Connection to RabbitMQ lost during the attempt ({Result}); noticed by {Signal}, closed by {Initiator}: {CloseReason}. The attempt was killed, JobFinished is not published and RunJob is not acked.")]
  private partial void LogFenced(JobResult result, FenceSignal signal, ShutdownInitiator? initiator, string? closeReason);
}
