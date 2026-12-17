using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Sandbox;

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

      services.AddSingleton<CgroupSubtree>();
      services.AddHostedService<CgroupStartupCheck>();
      services.AddHostedService<SandboxStartupCheck>();
      services.AddSingleton<IProcessRunner, ProcessRunner>();
      services.AddSingleton<IOutputSink, LoggerOutputSink>();
      services.TryAddSingleton(TimeProvider.System);

      return services;
    }
  }
}
