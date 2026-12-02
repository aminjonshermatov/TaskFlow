using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Options;

[OptionsValidator]
internal sealed partial class ValidateDispatcherOptions : IValidateOptions<DispatcherOptions>
{
}
