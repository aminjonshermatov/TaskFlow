using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Workers;

internal sealed class WorkersOptions
{
  public const string SectionName = "Workers";

  [Range(typeof(TimeSpan), "00:00:03", "00:10:00", ErrorMessage = "AliveWindow must be in [3s, 10m]")]
  public TimeSpan AliveWindow { get; set; } = TimeSpan.FromSeconds(15);

  [Range(typeof(TimeSpan), "00:01:00", "7.00:00:00", ErrorMessage = "Retention must be in [1m, 7d]")]
  public TimeSpan Retention { get; set; } = TimeSpan.FromHours(1);

  [Range(typeof(TimeSpan), "00:00:01", "01:00:00", ErrorMessage = "CleanupInterval must be in [1s, 1h]")]
  public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(5);
}

[OptionsValidator]
internal sealed partial class ValidateWorkersOptions : IValidateOptions<WorkersOptions>
{
}
