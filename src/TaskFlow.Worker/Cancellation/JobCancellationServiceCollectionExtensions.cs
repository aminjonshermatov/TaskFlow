using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Cancellation;

internal static class JobCancellationServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddJobCancellation()
    {
      services
        .AddOptions<JobCancellationOptions>()
        .BindConfiguration(JobCancellationOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(
        ServiceDescriptor.Singleton<IValidateOptions<JobCancellationOptions>, ValidateJobCancellationOptions>());
      services.TryAddSingleton<JobCancellationRegistry>();
      services.TryAddScoped<IAttemptStartCheck, SagaAttemptStartCheck>();

      return services;
    }
  }
}
