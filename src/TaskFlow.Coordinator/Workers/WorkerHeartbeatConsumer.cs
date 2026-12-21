using MassTransit;

using Npgsql;

using TaskFlow.Contracts.Workers;

namespace TaskFlow.Coordinator.Workers;

internal sealed class WorkerHeartbeatConsumer(WorkerStore store, TimeProvider timeProvider) : IConsumer<WorkerHeartbeat>
{
  public Task Consume(ConsumeContext<WorkerHeartbeat> context) =>
    store.UpsertAsync(context.Message, timeProvider.GetUtcNow(), context.CancellationToken);
}

internal sealed class WorkerHeartbeatConsumerDefinition : ConsumerDefinition<WorkerHeartbeatConsumer>
{
  protected override void ConfigureConsumer(
    IReceiveEndpointConfigurator endpointConfigurator,
    IConsumerConfigurator<WorkerHeartbeatConsumer> consumerConfigurator,
    IRegistrationContext context)
  {
    if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
    {
      rabbit.SetQuorumQueue();
    }
    endpointConfigurator.UseMessageRetry(r =>
    {
      r.Handle<NpgsqlException>(e => e.IsTransient);
      r.Intervals(100, 500);
    });
    endpointConfigurator.DiscardFaultedMessages();
  }
}
