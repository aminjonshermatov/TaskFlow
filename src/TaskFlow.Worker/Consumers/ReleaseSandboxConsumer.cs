using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed class ReleaseSandboxConsumer(SandboxHolds holds) : IConsumer<ReleaseSandbox>
{
  public Task Consume(ConsumeContext<ReleaseSandbox> ctx)
  {
    holds.Release(ctx.Message.JobId, ctx.Message.Attempt);
    return Task.CompletedTask;
  }
}

internal sealed class ReleaseSandboxConsumerDefinition : ConsumerDefinition<ReleaseSandboxConsumer>
{
  public ReleaseSandboxConsumerDefinition(WorkerIdentity worker)
  {
    Endpoint(e =>
    {
      e.Name = CancelJobConsumerDefinition.QueueName(worker.Id);
      e.Temporary = true;
    });
  }
}
