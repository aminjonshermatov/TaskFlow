using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Worker.Logs;

internal sealed class LogPumpOptions
{
  public const string SectionName = "JobLogs";

  [Range(1, 1000, ErrorMessage = "BatchSize must be in [1, 1000]")]
  public int BatchSize { get; set; } = 64;

  [Range(typeof(TimeSpan), "00:00:00.010", "00:00:10", ErrorMessage = "BatchInterval must be in [10ms, 10s]")]
  public TimeSpan BatchInterval { get; set; } = TimeSpan.FromMilliseconds(200);

  [Range(1, 1000, ErrorMessage = "MaxBatchesInFlight must be in [1, 1000]")]
  public int MaxBatchesInFlight { get; set; } = 32;

  [Range(16, 100_000, ErrorMessage = "BufferCapacity must be in [16, 100000]")]
  public int BufferCapacity { get; set; } = 1024;

  [Range(1024L, 1024L * 1024 * 1024, ErrorMessage = "MaxBytesPerAttempt must be in [1 KiB, 1 GiB]")]
  public long MaxBytesPerAttempt { get; set; } = 10L * 1024 * 1024;

  [Range(typeof(TimeSpan), "00:00:00", "00:01:00", ErrorMessage = "FlushTimeout must be in [0s, 1m]")]
  public TimeSpan FlushTimeout { get; set; } = TimeSpan.FromSeconds(2);
}
