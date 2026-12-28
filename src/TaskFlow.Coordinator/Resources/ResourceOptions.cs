using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Resources;

public sealed class ResourceOptions
{
  public const string SectionName = "Resources";

  public bool CleanupEnabled { get; init; } = true;

  [Range(typeof(TimeSpan), "00:00:01", "1.00:00:00")]
  public TimeSpan CleanupInterval { get; init; } = TimeSpan.FromMinutes(1);

  [Range(1, 10_000)]
  public int CleanupChunk { get; init; } = 100;

  [Range(typeof(TimeSpan), "00:01:00", "7.00:00:00")]
  public TimeSpan UploadUrlLifetime { get; init; } = TimeSpan.FromHours(1);

  [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
  public TimeSpan AttemptTransferWindow { get; init; } = TimeSpan.FromMinutes(25);

  [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
  public TimeSpan DownloadUrlLifetime { get; init; } = TimeSpan.FromMinutes(5);
}

[OptionsValidator]
internal sealed partial class ValidateResourceOptions : IValidateOptions<ResourceOptions>
{
}
