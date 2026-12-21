using MassTransit;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Events;

internal static class JobStatusEventsExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddJobStatusHub()
    {
      services
        .AddOptions<EventStreamOptions>()
        .BindConfiguration(EventStreamOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EventStreamOptions>, ValidateEventStreamOptions>());
      services.TryAddSingleton(_ => CoordinatorInstance.Create());
      services.TryAddSingleton<EventStreamMetrics>();
      services.TryAddSingleton<JobStatusHub>();
      return services;
    }
  }

  extension(IBusRegistrationConfigurator configurator)
  {
    public IBusRegistrationConfigurator AddJobStatusEvents()
    {
      configurator.AddConsumer<JobStatusChangedConsumer, JobStatusChangedConsumerDefinition>();
      configurator.AddReceiveEndpointObserver<StatusEventsEndpointObserver>();
      return configurator;
    }
  }
}
