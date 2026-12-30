using Microsoft.Extensions.DependencyInjection.Extensions;

namespace TaskFlow.Coordinator.Templates;

internal static class TemplateServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddTemplates()
    {
      services.TryAddSingleton<TemplateMetrics>();
      return services;
    }
  }
}
