using MassTransit;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TaskFlow.Worker.Execution;

namespace TaskFlow.Worker.Hosting;

internal static class WorkerShutdownServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddWorkerShutdown()
    {
      services
        .AddOptions<WorkerShutdownOptions>()
        .BindConfiguration(WorkerShutdownOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(
        ServiceDescriptor.Singleton<IValidateOptions<WorkerShutdownOptions>, ValidateWorkerShutdownOptions>());
      services.TryAddEnumerable(
        ServiceDescriptor.Singleton<IValidateOptions<WorkerShutdownOptions>, ValidateWorkerShutdownBudget>());

      services.TryAddSingleton<WorkerShutdownSignal>();

      services
        .AddOptions<HostOptions>()
        .Configure<IOptions<WorkerShutdownOptions>>((host, shutdown) =>
          host.ShutdownTimeout = shutdown.Value.HostShutdownTimeout);

      services
        .AddOptions<MassTransitHostOptions>()
        .Configure<IOptions<WorkerShutdownOptions>, IOptions<ProcessRunnerOptions>>((bus, shutdown, runner) =>
          bus.StopTimeout = shutdown.Value.StopBudget(runner.Value));

      return services;
    }
  }
}
