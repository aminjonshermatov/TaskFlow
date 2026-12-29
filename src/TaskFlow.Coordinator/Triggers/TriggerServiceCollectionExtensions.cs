using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Triggers;

internal static class TriggerServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddTriggers()
    {
      services
        .AddOptions<TriggerOptions>()
        .BindConfiguration(TriggerOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<TriggerOptions>, ValidateTriggerOptions>());
      services.TryAddSingleton<TriggerMetrics>();
      services.TryAddScoped<TriggerFirer>();
      services.AddHostedService<TriggerScheduler>();
      return services;
    }
  }
}
