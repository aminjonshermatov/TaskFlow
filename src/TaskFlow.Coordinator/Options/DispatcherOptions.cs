using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Coordinator.Options;

internal sealed class DispatcherOptions
{
  public const string SectionName = "Dispatcher";

  [Range(typeof(TimeSpan), "00:00:01", "00:00:30", ErrorMessage = "The timeout must be in [1s, 30s]")]
  public TimeSpan TickInterval { get; set; } = TimeSpan.FromSeconds(1);

  [Range(1, 100, ErrorMessage = "Positive integers <= 100")]
  public int BatchSize { get; set; } = 50;

  [Range(typeof(TimeSpan), "00:00:01", "00:05:00", ErrorMessage = "The timeout must be in [1s, 5m]")]
  public TimeSpan IdleInTransactionSessionTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
