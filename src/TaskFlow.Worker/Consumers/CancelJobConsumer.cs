using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Cancellation;

namespace TaskFlow.Worker.Consumers;

internal sealed partial class CancelJobConsumer(
  JobCancellationRegistry cancellations,
  ILogger<CancelJobConsumer> logger) : IConsumer<CancelJob>
{
  public async Task Consume(ConsumeContext<CancelJob> ctx)
  {
    var jobId = ctx.Message.JobId;
    if (await cancellations.CancelAsync(jobId))
    {
      LogStoppingRunningJob(jobId);
    }
    else
    {
      LogNotRunningHere(jobId);
    }
  }

  [LoggerMessage(1, LogLevel.Information, "CancelJob for the running job {JobId}: stopping its process.")]
  private partial void LogStoppingRunningJob(Guid jobId);

  [LoggerMessage(2, LogLevel.Debug, "CancelJob for job {JobId}, which is not running here: ignored, the saga answers the start check of its RunJob.")]
  private partial void LogNotRunningHere(Guid jobId);
}
