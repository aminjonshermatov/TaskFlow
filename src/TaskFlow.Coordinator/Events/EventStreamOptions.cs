using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Events;

internal sealed class EventStreamOptions
{
  public const string SectionName = "EventStream";

  [Range(typeof(TimeSpan), "00:00:00.050", "00:05:00", ErrorMessage = "KeepAliveInterval must be in [50ms, 5m]")]
  public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(15);

  [Range(1, 100_000, ErrorMessage = "ConnectionBuffer must be in [1, 100000]")]
  public int ConnectionBuffer { get; set; } = 256;
}

[OptionsValidator]
internal sealed partial class ValidateEventStreamOptions : IValidateOptions<EventStreamOptions>
{
}
