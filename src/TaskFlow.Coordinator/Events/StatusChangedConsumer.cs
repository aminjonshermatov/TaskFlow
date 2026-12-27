using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;

namespace TaskFlow.Coordinator.Events;

internal sealed class StatusChangedConsumer(JobStatusHub hub) : IConsumer<JobStatusChanged>, IConsumer<RunStatusChanged>
{
  public Task Consume(ConsumeContext<JobStatusChanged> context)
  {
    hub.Publish(context.Message);
    return Task.CompletedTask;
  }

  public Task Consume(ConsumeContext<RunStatusChanged> context)
  {
    hub.Publish(context.Message);
    return Task.CompletedTask;
  }
}

internal sealed class StatusChangedConsumerDefinition : ConsumerDefinition<StatusChangedConsumer>
{
  public const string QueuePrefix = "coordinator-ui";

  public StatusChangedConsumerDefinition(CoordinatorInstance instance)
  {
    Endpoint(e =>
    {
      e.Name = QueueName(instance.Id);
      e.Temporary = true;
    });
  }

  public static string QueueName(string instanceId) => $"{QueuePrefix}-{instanceId}";
}
