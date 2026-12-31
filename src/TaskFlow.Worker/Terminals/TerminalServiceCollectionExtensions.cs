using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Tracing;
using TaskFlow.Worker.Execution.Terminals;

namespace TaskFlow.Worker.Terminals;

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
      services.TryAddSingleton<AttemptTerminals>();
      services.TryAddSingleton<TerminalHost>();
      services.AddUntracedQueues(TerminalQueues.Prefix);
      return services;
    }
  }
}
