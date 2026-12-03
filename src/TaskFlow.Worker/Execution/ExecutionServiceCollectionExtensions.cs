using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Execution;

internal static class ExecutionServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddProcessExecution()
    {
      services
        .AddOptions<ProcessRunnerOptions>()
        .BindConfiguration(ProcessRunnerOptions.SectionName)
        .ValidateOnStart();
      services.AddSingleton<IValidateOptions<ProcessRunnerOptions>, ValidateProcessRunnerOptions>();

      services.AddSingleton<IOutputSink, LoggerOutputSink>();
      services.TryAddSingleton(TimeProvider.System);

      return services;
    }
  }
}
