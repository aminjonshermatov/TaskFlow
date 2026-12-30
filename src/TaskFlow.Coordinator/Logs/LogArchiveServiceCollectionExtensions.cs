using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Logs;

internal static class LogArchiveServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddLogArchive()
    {
      if (services.Any(d => d.ServiceType == typeof(LogArchiveMetrics)))
      {
        return services;
      }

      services
        .AddOptions<LogArchiveOptions>()
        .BindConfiguration(LogArchiveOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LogArchiveOptions>, ValidateLogArchiveOptions>());

      services.TryAddSingleton<LogStreamConnection>();
      services.TryAddSingleton<LogArchiveMetrics>();
      services.TryAddScoped<LogArchiveStore>();
      services.TryAddScoped<LogSegmentStore>();
      services.TryAddSingleton<LogArchiveCleanup>();
      services.AddHostedService<LogArchiver>();
      services.AddHostedService(sp => sp.GetRequiredService<LogArchiveCleanup>());

      return services;
    }

    public IServiceCollection AddJobLogStreaming()
    {
      services
        .AddOptions<LogStreamOptions>()
        .BindConfiguration(LogStreamOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LogStreamOptions>, ValidateLogStreamOptions>());
      services.TryAddSingleton<LogStreamConnection>();
      services.TryAddSingleton<JobLogStreamReader>();
      services.TryAddScoped<LogArchiveStore>();
      services.TryAddScoped<LogHistoryReader>();

      return services;
    }
  }
}
