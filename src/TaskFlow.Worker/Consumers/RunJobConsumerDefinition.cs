using MassTransit;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Worker.Consumers;

internal sealed class RunJobConsumerDefinition : ConsumerDefinition<RunJobConsumer>
{
  public RunJobConsumerDefinition()
  {
    EndpointName = KebabCaseEndpointNameFormatter.Instance.Message<RunJob>();
    ConcurrentMessageLimit = 1;
  }

  protected override void ConfigureConsumer(
    IReceiveEndpointConfigurator endpointConfigurator,
    IConsumerConfigurator<RunJobConsumer> consumerConfigurator,
    IRegistrationContext context)
  {
    endpointConfigurator.PrefetchCount = 1;

    if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
    {
      rabbit.SetQuorumQueue();
      rabbit.SetQueueArgument("x-consumer-timeout", (long)RunJobQueue.ConsumerTimeout.TotalMilliseconds);
    }
  }
}
