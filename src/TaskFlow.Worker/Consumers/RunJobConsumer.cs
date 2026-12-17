using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Messaging;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed partial class RunJobConsumer(
  IProcessRunner runner,
  IOutputSink output,
  WorkerIdentity worker,
  TimeProvider timeProvider,
  WorkerMetrics metrics,
  WorkerShutdownSignal shutdown,
  IConnectionWatcher connectionWatcher,
  ILogger<RunJobConsumer> logger) : IConsumer<RunJob>
{
  public const string WorkerShutdownError = "worker_shutdown";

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
    using var killCts = CancellationTokenSource.CreateLinkedTokenSource(ct, fence.Lost);
    var result = await runner.RunAsync(request, output, shutdown.JobDeadline, killCts.Token);

    if (fence.IsLost)
    {
      LogFenced(result.Result);
      return;
    }

    if (result.Result == JobResult.Canceled && shutdown.JobDeadline.IsCancellationRequested)
    {
      LogStoppedByShutdown();
      result = result with { Result = JobResult.Failed, Error = WorkerShutdownError };
    }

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

  [LoggerMessage(5, LogLevel.Warning, "Connection to RabbitMQ lost during the attempt ({Result}); the attempt was killed, JobFinished is not published and RunJob is not acked.")]
  private partial void LogFenced(JobResult result);
}
