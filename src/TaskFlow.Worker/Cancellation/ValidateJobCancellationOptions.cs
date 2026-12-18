using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Cancellation;

[OptionsValidator]
internal sealed partial class ValidateJobCancellationOptions : IValidateOptions<JobCancellationOptions>
{
}
