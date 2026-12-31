using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution.Pauses;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed class PauseAttemptConsumer(AttemptPauses pauses) : IConsumer<PauseAttempt>
{
  public Task Consume(ConsumeContext<PauseAttempt> ctx) => pauses.PauseAsync(ctx.Message.JobId, ctx.Message.Attempt);
}

internal sealed class PauseAttemptConsumerDefinition : ConsumerDefinition<PauseAttemptConsumer>
{
  public PauseAttemptConsumerDefinition(WorkerIdentity worker)
  {
    Endpoint(e =>
    {
      e.Name = CancelJobConsumerDefinition.QueueName(worker.Id);
      e.Temporary = true;
    });
  }
}
