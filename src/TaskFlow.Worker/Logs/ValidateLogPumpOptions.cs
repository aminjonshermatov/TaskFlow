using Microsoft.Extensions.Options;

using TaskFlow.Worker.Hosting;

namespace TaskFlow.Worker.Logs;

[OptionsValidator]
internal sealed partial class ValidateLogPumpOptions : IValidateOptions<LogPumpOptions>
{
}

internal sealed class ValidateLogFlushBudget : IValidateOptions<LogPumpOptions>
{
  public ValidateOptionsResult Validate(string? name, LogPumpOptions options) =>
    options.FlushTimeout < WorkerShutdownOptions.FinishReserve
      ? ValidateOptionsResult.Success
      : ValidateOptionsResult.Fail(
        $"FlushTimeout ({options.FlushTimeout}) must be below the reserve for publishing JobFinished " +
        $"({WorkerShutdownOptions.FinishReserve}) in the worker shutdown budget.");
}
