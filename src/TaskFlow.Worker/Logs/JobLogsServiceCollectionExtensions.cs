using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Logs;

internal static class JobLogsServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddJobLogs()
    {
      services
        .AddOptions<LogPumpOptions>()
        .BindConfiguration(LogPumpOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LogPumpOptions>, ValidateLogPumpOptions>());
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LogPumpOptions>, ValidateLogFlushBudget>());

      services.TryAddSingleton<StreamLogBatchPublisher>();
      services.TryAddSingleton<ILogBatchPublisher>(sp => sp.GetRequiredService<StreamLogBatchPublisher>());
      services.AddHostedService(sp => sp.GetRequiredService<StreamLogBatchPublisher>());
      services.TryAddSingleton<ILogPumpFactory, LogPumpFactory>();

      return services;
    }
  }
}
