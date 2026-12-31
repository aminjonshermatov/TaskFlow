using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Execution.Pauses;
using TaskFlow.Worker.Execution.Sandbox;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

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
        .PostConfigure<IOptions<ResourceTransferOptions>>((runner, transfers) =>
          runner.SandboxHiddenPaths = [.. runner.SandboxHiddenPaths, Path.GetFullPath(transfers.Value.CacheRoot)])
        .ValidateOnStart();
      services.AddSingleton<IValidateOptions<ProcessRunnerOptions>, ValidateProcessRunnerOptions>();

      services
        .AddOptions<AttemptLimitsOptions>()
        .BindConfiguration(AttemptLimitsOptions.SectionName)
        .Validate(options => options.DefaultsFit, "Limits: the default memory and CPU must not exceed the maximum.")
        .ValidateOnStart();
      services.AddSingleton<IValidateOptions<AttemptLimitsOptions>, ValidateAttemptLimitsOptions>();

      services.AddSingleton<CgroupSubtree>();
      services.AddSingleton<IAttemptKiller, CgroupAttemptKiller>();
      services.AddHostedService<CgroupStartupCheck>();
      services.AddSingleton<ResourceCache>();
      services.AddHostedService(provider => provider.GetRequiredService<ResourceCache>());
      services.AddHostedService<SandboxStartupCheck>();
      services
        .AddOptions<ResourceTransferOptions>()
        .BindConfiguration(ResourceTransferOptions.SectionName)
        .ValidateOnStart();
      services.AddSingleton<IValidateOptions<ResourceTransferOptions>, ValidateResourceTransferOptions>();
      services.AddHttpClient(ResourceTransfers.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
      services.AddSingleton<IResourceTransfers, ResourceTransfers>();
      services.TryAddSingleton<AttemptTerminals>();
      services.AddSandboxHolds();
      services.TryAddSingleton<AttemptPauses>();
      services.AddSingleton<IProcessRunner, ProcessRunner>();
      services.TryAddSingleton(TimeProvider.System);

      return services;
    }

    public IServiceCollection AddSandboxHolds()
    {
      services
        .AddOptions<SandboxHoldOptions>()
        .BindConfiguration(SandboxHoldOptions.SectionName)
        .ValidateOnStart();
      services.AddSingleton<IValidateOptions<SandboxHoldOptions>, ValidateSandboxHoldOptions>();
      services.AddSingleton<SandboxHolds>();
      services.AddHostedService(provider => provider.GetRequiredService<SandboxHolds>());

      return services;
    }
  }
}
