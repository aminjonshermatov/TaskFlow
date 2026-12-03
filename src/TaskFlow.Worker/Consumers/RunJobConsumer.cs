using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed partial class RunJobConsumer(
  IProcessRunner runner,
  IOutputSink output,
  WorkerIdentity worker,
  TimeProvider timeProvider,
  ILogger<RunJobConsumer> logger) : IConsumer<RunJob>
{
  public const string WorkerShutdownError = "worker_shutdown";

  public async Task Consume(ConsumeContext<RunJob> context)
  {
    var job = context.Message;
    var ct = context.CancellationToken;

    using var scope = logger.BeginScope(new Dictionary<string, object>
    {
      ["JobId"] = job.JobId,
      ["Attempt"] = job.Attempt,
      ["WorkerId"] = worker.Id,
    });

    await context.Publish(
      new JobStarted(job.JobId, job.Attempt, worker.Id, timeProvider.GetUtcNow()),
      ct);
    LogJobStarted();

    var request = new ProcessRunRequest(
      job.JobId,
      job.Attempt,
      job.Command,
      TimeSpan.FromSeconds(job.TimeoutSeconds));
    var result = await runner.RunAsync(request, output, ct);

    if (result.Result == JobResult.Canceled && ct.IsCancellationRequested)
    {
      result = result with { Result = JobResult.Failed, Error = WorkerShutdownError };
    }

    await context.Publish(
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
}
