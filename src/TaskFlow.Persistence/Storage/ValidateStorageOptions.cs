using Microsoft.Extensions.Options;

namespace TaskFlow.Persistence.Storage;

[OptionsValidator]
internal sealed partial class ValidateStorageOptions : IValidateOptions<StorageOptions>
{
}
