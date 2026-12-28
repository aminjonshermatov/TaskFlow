using MassTransit;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

internal sealed class JobStateSagaDefinition : SagaDefinition<JobState>
{
  private const int JobPartitions = 32;

  protected override void ConfigureSaga(
    IReceiveEndpointConfigurator endpointConfigurator,
    ISagaConfigurator<JobState> sagaConfigurator,
    IRegistrationContext ctx)
  {
    if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
    {
      rabbit.SetQuorumQueue();
    }
    endpointConfigurator.UseMessageRetry(SagaRetryPolicy.Configure);
    endpointConfigurator.UsePartitioner(JobPartitions, context => context.CorrelationId ?? Guid.Empty);

    endpointConfigurator.UseEntityFrameworkOutbox<TaskFlowDbContext>(ctx);
  }
}
