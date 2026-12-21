using MassTransit;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Coordinator.Events;

internal sealed class JobStatusChangedConsumer(JobStatusHub hub) : IConsumer<JobStatusChanged>
{
  public Task Consume(ConsumeContext<JobStatusChanged> context)
  {
    hub.Publish(context.Message);
    return Task.CompletedTask;
  }
}

internal sealed class JobStatusChangedConsumerDefinition : ConsumerDefinition<JobStatusChangedConsumer>
{
  public const string QueuePrefix = "coordinator-ui";

  public JobStatusChangedConsumerDefinition(CoordinatorInstance instance)
  {
    Endpoint(e =>
    {
      e.Name = QueueName(instance.Id);
      e.Temporary = true;
    });
  }

  public static string QueueName(string instanceId) => $"{QueuePrefix}-{instanceId}";
}
