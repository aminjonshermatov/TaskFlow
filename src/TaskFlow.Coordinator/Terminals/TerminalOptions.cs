using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Terminals;

internal sealed class TerminalOptions : IValidatableObject
{
  public const string SectionName = "Terminal";

  public bool Enabled { get; set; }

  public string[] AllowedOrigins { get; set; } = [];

  [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00", ErrorMessage = "ReadyTimeout must be in [100ms, 1m]")]
  public TimeSpan ReadyTimeout { get; set; } = TimeSpan.FromSeconds(5);

  [Range(typeof(TimeSpan), "00:00:00.050", "00:05:00", ErrorMessage = "KeepAliveInterval must be in [50ms, 5m]")]
  public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(10);

  [Range(typeof(TimeSpan), "00:00:00.100", "00:30:00", ErrorMessage = "SilenceTimeout must be in [100ms, 30m]")]
  public TimeSpan SilenceTimeout { get; set; } = TimeSpan.FromSeconds(30);

  public bool IsAllowed(string? origin) =>
    AllowedOrigins.Any(allowed => string.Equals(new Uri(allowed).GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase));

  public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
  {
    if (SilenceTimeout <= KeepAliveInterval)
    {
      yield return new ValidationResult("SilenceTimeout must be greater than KeepAliveInterval", [nameof(SilenceTimeout)]);
    }
    if (Enabled && AllowedOrigins.Length == 0)
    {
      yield return new ValidationResult("AllowedOrigins must not be empty when the terminal is enabled", [nameof(AllowedOrigins)]);
    }
    foreach (var origin in AllowedOrigins.Where(origin => !IsOrigin(origin)))
    {
      yield return new ValidationResult(
        $"'{origin}' is not an origin, expected scheme://host[:port] without a path", [nameof(AllowedOrigins)]);
    }
  }

  private static bool IsOrigin(string value) =>
    Uri.TryCreate(value, UriKind.Absolute, out var uri)
    && uri.Scheme is "http" or "https"
    && uri.UserInfo.Length == 0
    && value.AsSpan(uri.Scheme.Length + Uri.SchemeDelimiter.Length).IndexOfAny("/?#\\") < 0;
}

[OptionsValidator]
internal sealed partial class ValidateTerminalOptions : IValidateOptions<TerminalOptions>
{
}
