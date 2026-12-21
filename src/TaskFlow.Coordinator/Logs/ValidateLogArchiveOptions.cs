using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Logs;

[OptionsValidator]
internal sealed partial class ValidateLogArchiveOptions : IValidateOptions<LogArchiveOptions>
{
}
