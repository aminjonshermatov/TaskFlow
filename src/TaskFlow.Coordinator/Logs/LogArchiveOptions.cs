using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Coordinator.Logs;

internal sealed class LogArchiveOptions
{
  public const string SectionName = "LogArchive";

  public bool Enabled { get; set; } = true;

  [Required]
  public string ConsumerName { get; set; } = "taskflow-log-archiver";

  [Range(1, 10_000, ErrorMessage = "MaxBatchesPerInsert must be in [1, 10000]")]
  public int MaxBatchesPerInsert { get; set; } = 256;

  [Range(typeof(TimeSpan), "00:00:00.010", "00:00:30", ErrorMessage = "FlushInterval must be in [10ms, 30s]")]
  public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMilliseconds(500);

  [Range(16, 100_000, ErrorMessage = "BufferCapacity must be in [16, 100000]")]
  public int BufferCapacity { get; set; } = 1024;

  [Range(typeof(TimeSpan), "01:00:00", "365.00:00:00", ErrorMessage = "Retention must be in [1h, 365d]")]
  public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);

  [Range(typeof(TimeSpan), "01:00:00", "3650.00:00:00", ErrorMessage = "TotalRetention must be in [1h, 3650d]")]
  public TimeSpan TotalRetention { get; set; } = TimeSpan.FromDays(30);

  [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00", ErrorMessage = "CleanupInterval must be in [1m, 1d]")]
  public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(1);

  [Range(100, 1_000_000, ErrorMessage = "CleanupChunk must be in [100, 1000000]")]
  public int CleanupChunk { get; set; } = 10_000;
}
