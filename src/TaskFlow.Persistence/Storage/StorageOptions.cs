using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Persistence.Storage;

public sealed class StorageOptions
{
  public const string SectionName = "Storage";

  [Required]
  public Uri? Endpoint { get; init; }

  public Uri? PublicEndpoint { get; init; }

  [Required(AllowEmptyStrings = false)]
  public string AccessKey { get; init; } = "";

  [Required(AllowEmptyStrings = false)]
  public string SecretKey { get; init; } = "";

  [Required(AllowEmptyStrings = false)]
  [RegularExpression("^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]$")]
  public string Bucket { get; init; } = "taskflow";

  [Required(AllowEmptyStrings = false)]
  public string Region { get; init; } = "us-east-1";
}
