using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Resources;

namespace TaskFlow.Worker.Resources;

internal sealed class ResourceTransferOptions
{
  public const string SectionName = "Resources";

  [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
  public TimeSpan DownloadTimeout { get; set; } = TimeSpan.FromMinutes(10);

  [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
  public TimeSpan UploadTimeout { get; set; } = TimeSpan.FromMinutes(10);

  [Range(1, 16)]
  public int TransferConcurrency { get; set; } = 4;

  [Range(1, ResourceLimits.MaxSizeBytes)]
  public long MaxSizeBytes { get; set; } = ResourceLimits.MaxSizeBytes;

  [Required]
  public string CacheRoot { get; set; } = Path.Combine(Path.GetTempPath(), "taskflow", "cache");

  [Range(0, long.MaxValue)]
  public long CacheMaxBytes { get; set; } = 5L << 30;
}

[OptionsValidator]
internal sealed partial class ValidateResourceTransferOptions : IValidateOptions<ResourceTransferOptions>
{
}
