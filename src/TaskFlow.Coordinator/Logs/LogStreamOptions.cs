using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Coordinator.Logs;

internal sealed class LogStreamOptions
{
  public const string SectionName = "LogStream";

  [Range(typeof(TimeSpan), "00:00:00.050", "00:05:00", ErrorMessage = "KeepAliveInterval must be in [50ms, 5m]")]
  public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(15);

  [Range(typeof(TimeSpan), "00:00:00", "00:05:00", ErrorMessage = "NoMarkerTimeout must be in [0s, 5m]")]
  public TimeSpan NoMarkerTimeout { get; set; } = TimeSpan.FromSeconds(5);

  [Range(typeof(TimeSpan), "00:00:00", "01:00:00", ErrorMessage = "OffsetMargin must be in [0s, 1h]")]
  public TimeSpan OffsetMargin { get; set; } = TimeSpan.FromMinutes(1);

  [Range(1, 10_000, ErrorMessage = "ConnectionBuffer must be in [1, 10000]")]
  public int ConnectionBuffer { get; set; } = 64;
}
