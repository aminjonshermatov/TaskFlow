using MassTransit;

using TaskFlow.Coordinator.Sagas;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.Coordinator.Bootstrap;

internal static class ServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddDbContextHealthCheck()
    {
      services.AddHealthChecks().AddDbContextCheck<TaskFlowDbContext>("postgres", tags: [HealthTags.Ready]);

      return services;
    }
  }

  extension(IBusRegistrationConfigurator configurator)
  {
    public IBusRegistrationConfigurator AddJobSaga()
    {
      configurator
        .AddSagaStateMachine<JobStateMachine, JobState, JobStateSagaDefinition>()
        .EntityFrameworkRepository(r =>
        {
          r.ConcurrencyMode = ConcurrencyMode.Pessimistic;
          r.ExistingDbContext<TaskFlowDbContext>();
          r.UsePostgres();
        });
      configurator
        .AddEntityFrameworkOutbox<TaskFlowDbContext>(options =>
        {
          options.UsePostgres();
          options.UseBusOutbox();
        });

      return configurator;
    }
  }
}
