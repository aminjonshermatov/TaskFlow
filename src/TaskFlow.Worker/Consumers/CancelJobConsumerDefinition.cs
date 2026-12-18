using MassTransit;

using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Consumers;

internal sealed class CancelJobConsumerDefinition : ConsumerDefinition<CancelJobConsumer>
{
  public const string QueuePrefix = "worker-control";

  public CancelJobConsumerDefinition(WorkerIdentity worker)
  {
    Endpoint(e =>
    {
      e.Name = QueueName(worker.Id);
      e.Temporary = true;
    });
  }

  public static string QueueName(string workerId) => $"{QueuePrefix}-{workerId}";
}
