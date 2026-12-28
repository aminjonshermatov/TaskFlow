using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Monitoring;

internal static class StateGaugesServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddStateGauges()
    {
      services
        .AddOptions<StateGaugesOptions>()
        .BindConfiguration(StateGaugesOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<StateGaugesOptions>, ValidateStateGaugesOptions>());
      services.TryAddScoped<StateSnapshotStore>();
      services.TryAddSingleton<StateGauges>();
      services.TryAddScoped<ResourceSnapshotStore>();
      services.TryAddSingleton<ResourceGauges>();
      services.AddHostedService<StateGaugesRefresher>();

      return services;
    }
  }
}
