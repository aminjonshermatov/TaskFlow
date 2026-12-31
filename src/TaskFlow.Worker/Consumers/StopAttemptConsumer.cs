using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed partial class StopAttemptConsumer(
  JobCancellationRegistry cancellations,
  IAttemptKiller killer,
  SandboxHolds holds,
  ILogger<StopAttemptConsumer> logger) : IConsumer<StopAttempt>
{
  public async Task Consume(ConsumeContext<StopAttempt> ctx)
  {
    var (jobId, attempt) = (ctx.Message.JobId, ctx.Message.Attempt);
    holds.Release(jobId, attempt);
    if (!await cancellations.StopAsync(jobId, attempt))
    {
      LogNotHere(jobId, attempt);
      return;
    }

    var killed = await killer.KillAsync(jobId, attempt, ctx.CancellationToken);
    LogStopped(jobId, attempt, killed);
  }

  [LoggerMessage(1, LogLevel.Warning, "StopAttempt for job {JobId} attempt {Attempt}: the coordinator found it overdue; its cgroup was killed: {Killed}, JobFinished will not be published.")]
  private partial void LogStopped(Guid jobId, int attempt, bool killed);

  [LoggerMessage(2, LogLevel.Debug, "StopAttempt for job {JobId} attempt {Attempt}, which is not running here.")]
  private partial void LogNotHere(Guid jobId, int attempt);
}

internal sealed class StopAttemptConsumerDefinition : ConsumerDefinition<StopAttemptConsumer>
{
  public StopAttemptConsumerDefinition(WorkerIdentity worker)
  {
    Endpoint(e =>
    {
      e.Name = CancelJobConsumerDefinition.QueueName(worker.Id);
      e.Temporary = true;
    });
  }
}
