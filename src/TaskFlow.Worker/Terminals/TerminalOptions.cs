using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Terminals;

internal sealed class TerminalOptions : IValidatableObject
{
  public const string SectionName = "Terminal";

  public bool Enabled { get; set; } = true;

  [Range(typeof(TimeSpan), "00:00:00.050", "00:05:00", ErrorMessage = "KeepAliveInterval must be in [50ms, 5m]")]
  public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(10);

  [Range(typeof(TimeSpan), "00:00:00.100", "00:30:00", ErrorMessage = "SilenceTimeout must be in [100ms, 30m]")]
  public TimeSpan SilenceTimeout { get; set; } = TimeSpan.FromSeconds(30);

  public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
  {
    if (SilenceTimeout <= KeepAliveInterval)
    {
      yield return new ValidationResult("SilenceTimeout must be greater than KeepAliveInterval", [nameof(SilenceTimeout)]);
    }
  }
}

[OptionsValidator]
internal sealed partial class ValidateTerminalOptions : IValidateOptions<TerminalOptions>
{
}
