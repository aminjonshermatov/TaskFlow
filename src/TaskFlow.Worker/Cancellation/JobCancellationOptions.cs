using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Worker.Cancellation;

internal sealed class JobCancellationOptions
{
  public const string SectionName = "JobCancellation";

  [Range(typeof(TimeSpan), "00:00:01", "00:05:00", ErrorMessage = "StartCheckTimeout must be in [1s, 5m]")]
  public TimeSpan StartCheckTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
