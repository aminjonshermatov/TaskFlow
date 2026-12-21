using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Heartbeats;

internal static class HeartbeatServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddWorkerHeartbeat()
    {
      services
        .AddOptions<HeartbeatOptions>()
        .BindConfiguration(HeartbeatOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<HeartbeatOptions>, ValidateHeartbeatOptions>());
      services.AddHostedService<HeartbeatService>();

      return services;
    }
  }
}
