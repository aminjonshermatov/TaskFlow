using System.Data;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Dispatching;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Options;
using TaskFlow.Coordinator.Runs;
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

    public IServiceCollection AddStorageHealthCheck()
    {
      services.AddHealthChecks().AddCheck<StorageHealthCheck>("storage", tags: [HealthTags.Ready]);

      return services;
    }

    public IServiceCollection AddJobDispatcher()
    {
      services.AddHostedService<JobDispatcher>();
      services.AddHostedService<JobsDueListener>();
      services.AddSingleton<WakeSignal>();
      services.AddScoped<IDueJobDispatcher, DueJobDispatcher>();
      services.AddJobMetrics();

      services
        .AddOptions<DispatcherOptions>()
        .BindConfiguration(DispatcherOptions.SectionName)
        .Validate(
          options => options.JobsDueListenerInitialDelay <= options.JobsDueListenerMaxDelay,
          "Must be InitialDelay <= MaxDelay")
        .ValidateOnStart();
      services.AddSingleton<IValidateOptions<DispatcherOptions>, ValidateDispatcherOptions>();

      return services;
    }
  }

  extension(IBusRegistrationConfigurator configurator)
  {
    public IBusRegistrationConfigurator AddSagas()
    {
      configurator.AddJobMetrics();
      configurator.AddRunMetrics();
      configurator
        .AddSagaStateMachine<JobStateMachine, JobState, JobStateSagaDefinition>()
        .EntityFrameworkRepository(r =>
        {
          r.ConcurrencyMode = ConcurrencyMode.Pessimistic;
          r.ExistingDbContext<TaskFlowDbContext>();
          r.UsePostgres();
          r.CustomizeQuery(query => query.Include(job => job.Attempts).Include(job => job.Inputs).AsSplitQuery());
        });
      configurator
        .AddSagaStateMachine<RunStateMachine, RunState, RunStateSagaDefinition>()
        .EntityFrameworkRepository(r =>
        {
          r.ConcurrencyMode = ConcurrencyMode.Pessimistic;
          r.ExistingDbContext<TaskFlowDbContext>();
          r.UsePostgres();
          r.CustomizeQuery(query => query.Include(run => run.Tasks).Include(run => run.Edges).Include(run => run.TaskOutputs).AsSplitQuery());
        });
      configurator
        .AddEntityFrameworkOutbox<TaskFlowDbContext>(options =>
        {
          options.UsePostgres();
          options.IsolationLevel = IsolationLevel.ReadCommitted;
          options.UseBusOutbox();
        });

      return configurator;
    }
  }
}
