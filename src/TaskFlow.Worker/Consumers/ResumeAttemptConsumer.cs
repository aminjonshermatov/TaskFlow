using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution.Pauses;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed class ResumeAttemptConsumer(AttemptPauses pauses) : IConsumer<ResumeAttempt>
{
  public Task Consume(ConsumeContext<ResumeAttempt> ctx) => pauses.ResumeAsync(ctx.Message.JobId, ctx.Message.Attempt);
}

internal sealed class ResumeAttemptConsumerDefinition : ConsumerDefinition<ResumeAttemptConsumer>
{
  public ResumeAttemptConsumerDefinition(WorkerIdentity worker)
  {
    Endpoint(e =>
    {
      e.Name = CancelJobConsumerDefinition.QueueName(worker.Id);
      e.Temporary = true;
    });
  }
}
