using MassTransit;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Hosting;

namespace TaskFlow.Worker.Consumers;

internal sealed class RunJobConsumerDefinition : ConsumerDefinition<RunJobConsumer>
{
  private readonly int _slots;

  public RunJobConsumerDefinition(IOptions<WorkerSlotsOptions> options)
  {
    _slots = options.Value.Slots;
    EndpointName = KebabCaseEndpointNameFormatter.Instance.Message<RunJob>();
    ConcurrentMessageLimit = _slots;
  }

  protected override void ConfigureConsumer(
    IReceiveEndpointConfigurator endpointConfigurator,
    IConsumerConfigurator<RunJobConsumer> consumerConfigurator,
    IRegistrationContext context)
  {
    endpointConfigurator.PrefetchCount = _slots;

    if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
    {
      rabbit.SetQuorumQueue();
      rabbit.SetQueueArgument("x-consumer-timeout", (long)RunJobQueue.ConsumerTimeout.TotalMilliseconds);
    }
  }
}
