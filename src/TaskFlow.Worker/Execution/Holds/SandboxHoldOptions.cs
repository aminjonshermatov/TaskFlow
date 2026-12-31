using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Execution.Holds;

internal sealed class SandboxHoldOptions
{
  public const string SectionName = "SandboxHold";

  [Range(0, 16, ErrorMessage = "MaxHeld must be in [0, 16]")]
  public int MaxHeld { get; set; } = 2;
}

[OptionsValidator]
internal sealed partial class ValidateSandboxHoldOptions : IValidateOptions<SandboxHoldOptions>
{
}
