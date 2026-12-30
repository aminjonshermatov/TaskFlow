using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Hosting;

internal sealed class WorkerSlotsOptions
{
  public const string SectionName = "Worker";

  [Range(1, 64, ErrorMessage = "Slots must be in [1, 64]")]
  public int Slots { get; set; } = 4;
}

[OptionsValidator]
internal sealed partial class ValidateWorkerSlotsOptions : IValidateOptions<WorkerSlotsOptions>
{
}

internal static class WorkerSlotsServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddWorkerSlots()
    {
      services
        .AddOptions<WorkerSlotsOptions>()
        .BindConfiguration(WorkerSlotsOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(
        ServiceDescriptor.Singleton<IValidateOptions<WorkerSlotsOptions>, ValidateWorkerSlotsOptions>());

      return services;
    }
  }
}
