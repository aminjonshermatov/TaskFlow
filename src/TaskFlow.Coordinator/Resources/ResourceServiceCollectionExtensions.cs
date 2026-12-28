using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Resources;

internal static class ResourceServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddResources()
    {
      services
        .AddOptions<ResourceOptions>()
        .BindConfiguration(ResourceOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ResourceOptions>, ValidateResourceOptions>());
      services.TryAddScoped<IJobResources, JobResources>();
      services.TryAddSingleton<ResourceCleanup>();
      services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<ResourceCleanup>());

      return services;
    }
  }
}
