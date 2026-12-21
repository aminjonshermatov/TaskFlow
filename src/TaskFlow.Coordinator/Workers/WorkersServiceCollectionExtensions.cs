using MassTransit;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Workers;

internal static class WorkersServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddWorkerRegistry()
    {
      services
        .AddOptions<WorkersOptions>()
        .BindConfiguration(WorkersOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<WorkersOptions>, ValidateWorkersOptions>());
      services.TryAddScoped<WorkerStore>();
      if (services.All(d => d.ServiceType != typeof(WorkerCleanup)))
      {
        services.AddSingleton<WorkerCleanup>();
        services.AddHostedService(sp => sp.GetRequiredService<WorkerCleanup>());
      }

      return services;
    }
  }

  extension(IBusRegistrationConfigurator configurator)
  {
    public IBusRegistrationConfigurator AddWorkerHeartbeats()
    {
      configurator.AddConsumer<WorkerHeartbeatConsumer, WorkerHeartbeatConsumerDefinition>();
      return configurator;
    }
  }
}
