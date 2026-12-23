using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Monitoring;

internal sealed class StateGaugesOptions
{
  public const string SectionName = "StateGauges";

  [Range(typeof(TimeSpan), "00:00:01", "00:10:00", ErrorMessage = "RefreshInterval must be in [1s, 10m]")]
  public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(15);

  [Range(typeof(TimeSpan), "00:00:00", "01:00:00", ErrorMessage = "StuckRunningGrace must be in [0, 1h]")]
  public TimeSpan StuckRunningGrace { get; set; } = TimeSpan.FromSeconds(30);

  public TimeSpan StaleAfter => RefreshInterval * 3;
}

[OptionsValidator]
internal sealed partial class ValidateStateGaugesOptions : IValidateOptions<StateGaugesOptions>
{
}
