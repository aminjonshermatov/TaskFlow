using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Logs;

[OptionsValidator]
internal sealed partial class ValidateLogStreamOptions : IValidateOptions<LogStreamOptions>
{
}
