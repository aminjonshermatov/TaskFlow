using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Worker.Cancellation;

internal sealed class JobCancellationOptions
{
  public const string SectionName = "JobCancellation";

  [Range(typeof(TimeSpan), "00:00:01", "7.00:00:00", ErrorMessage = "CanceledJobTtl must be in [1s, 7d]")]
  public TimeSpan CanceledJobTtl { get; set; } = TimeSpan.FromHours(24);

  [Range(1, 1_000_000, ErrorMessage = "CanceledJobCapacity must be in [1, 1000000]")]
  public int CanceledJobCapacity { get; set; } = 100_000;
}
