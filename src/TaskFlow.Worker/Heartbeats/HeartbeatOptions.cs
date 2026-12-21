using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Heartbeats;

internal sealed class HeartbeatOptions
{
  public const string SectionName = "Heartbeat";

  [Range(typeof(TimeSpan), "00:00:01", "00:01:00", ErrorMessage = "Interval must be in [1s, 1m]")]
  public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(5);

  public string? Host { get; set; }
}

[OptionsValidator]
internal sealed partial class ValidateHeartbeatOptions : IValidateOptions<HeartbeatOptions>
{
}
