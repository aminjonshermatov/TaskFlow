using MassTransit;

using TaskFlow.Contracts.Terminals;
using TaskFlow.Worker.Protocol;
using TaskFlow.Worker.Terminals;

namespace TaskFlow.Worker.Consumers;

internal sealed partial class OpenTerminalConsumer(TerminalHost terminals, ILogger<OpenTerminalConsumer> logger) : IConsumer<OpenTerminal>
{
  public Task Consume(ConsumeContext<OpenTerminal> ctx)
  {
    if (!terminals.TryOpen(ctx.Message))
    {
      LogIgnored(ctx.Message.JobId, ctx.Message.Attempt);
    }
    return Task.CompletedTask;
  }

  [LoggerMessage(1, LogLevel.Debug, "OpenTerminal for job {JobId} attempt {Attempt}: it is not running here or terminals are off, ignored.")]
  private partial void LogIgnored(Guid jobId, int attempt);
}

internal sealed class OpenTerminalConsumerDefinition : ConsumerDefinition<OpenTerminalConsumer>
{
  public OpenTerminalConsumerDefinition(WorkerIdentity worker)
  {
    Endpoint(e =>
    {
      e.Name = CancelJobConsumerDefinition.QueueName(worker.Id);
      e.Temporary = true;
    });
  }
}
