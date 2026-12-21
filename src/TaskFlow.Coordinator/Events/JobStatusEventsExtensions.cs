using MassTransit;

using Microsoft.Extensions.DependencyInjection.Extensions;

namespace TaskFlow.Coordinator.Events;

internal static class JobStatusEventsExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddJobStatusHub()
    {
      services.TryAddSingleton(_ => CoordinatorInstance.Create());
      services.TryAddSingleton<JobStatusHub>();
      return services;
    }
  }

  extension(IBusRegistrationConfigurator configurator)
  {
    public IBusRegistrationConfigurator AddJobStatusEvents()
    {
      configurator.AddConsumer<JobStatusChangedConsumer, JobStatusChangedConsumerDefinition>();
      return configurator;
    }
  }
}
