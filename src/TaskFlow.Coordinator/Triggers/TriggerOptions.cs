using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Triggers;

public sealed class TriggerOptions
{
  public const string SectionName = "Triggers";

  public bool Enabled { get; init; } = true;

  [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
  public TimeSpan TickInterval { get; init; } = TimeSpan.FromSeconds(1);

  [Range(1, 1000)]
  public int MaxFiresPerTick { get; init; } = 100;
}

[OptionsValidator]
internal sealed partial class ValidateTriggerOptions : IValidateOptions<TriggerOptions>
{
}
