using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Tracing;

namespace TaskFlow.Coordinator.Terminals;

internal static class TerminalServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddTerminals()
    {
      services
        .AddOptions<TerminalOptions>()
        .BindConfiguration(TerminalOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<TerminalOptions>, ValidateTerminalOptions>());
      services.TryAddSingleton<TerminalGateway>();
      services.AddUntracedQueues(TerminalQueues.Prefix);
      return services;
    }
  }
}
