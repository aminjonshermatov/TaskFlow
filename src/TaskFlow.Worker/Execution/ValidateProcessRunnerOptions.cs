using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Execution;

[OptionsValidator]
internal sealed partial class ValidateProcessRunnerOptions : IValidateOptions<ProcessRunnerOptions>
{
}
