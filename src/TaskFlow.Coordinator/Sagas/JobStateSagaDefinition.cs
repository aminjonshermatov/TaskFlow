using MassTransit;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Sagas;

internal sealed class JobStateSagaDefinition : SagaDefinition<JobState>
{
  protected override void ConfigureSaga(
    IReceiveEndpointConfigurator endpointConfigurator,
    ISagaConfigurator<JobState> sagaConfigurator,
    IRegistrationContext ctx)
  {
    if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
    {
      rabbit.SetQuorumQueue();
    }
    endpointConfigurator.UseMessageRetry(r =>
    {
      r.Handle<NpgsqlException>(e => e.IsTransient);
      r.Handle<DbUpdateException>(e => e.InnerException is NpgsqlException { IsTransient: true });
      r.Handle<DbUpdateException>(e => e.InnerException is PostgresException
      {
        SqlState: PostgresErrorCodes.UniqueViolation,
        ConstraintName: PostgresConstants.InboxStateUniqueConstraint
      });

      r.Intervals(100, 500, 1000, 2000);
    });

    endpointConfigurator.UseEntityFrameworkOutbox<TaskFlowDbContext>(ctx);
  }
}
