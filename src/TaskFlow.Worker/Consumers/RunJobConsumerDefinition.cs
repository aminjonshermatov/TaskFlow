using MassTransit;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Worker.Consumers;

internal sealed class RunJobConsumerDefinition : ConsumerDefinition<RunJobConsumer>
{
  public static readonly TimeSpan ConsumerTimeout = TimeSpan.FromHours(25);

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
      rabbit.SetQueueArgument("x-consumer-timeout", (long)ConsumerTimeout.TotalMilliseconds);
    }
  }
}
