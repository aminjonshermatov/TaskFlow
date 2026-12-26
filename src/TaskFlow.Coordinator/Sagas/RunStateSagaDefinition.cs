using MassTransit;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

internal sealed class RunStateSagaDefinition : SagaDefinition<RunState>
{
  private const int RunPartitions = 32;

  protected override void ConfigureSaga(
    IReceiveEndpointConfigurator endpointConfigurator,
    ISagaConfigurator<RunState> sagaConfigurator,
    IRegistrationContext ctx)
  {
    if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
    {
      rabbit.SetQuorumQueue();
    }
    endpointConfigurator.UseMessageRetry(JobStateRetryPolicy.Configure);
    endpointConfigurator.UsePartitioner(RunPartitions, context => context.CorrelationId ?? Guid.Empty);
    endpointConfigurator.UseEntityFrameworkOutbox<TaskFlowDbContext>(ctx);
  }
}
