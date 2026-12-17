using Microsoft.Extensions.Options;

using TaskFlow.Worker.Execution;

namespace TaskFlow.Worker.Hosting;

[OptionsValidator]
internal sealed partial class ValidateWorkerShutdownOptions : IValidateOptions<WorkerShutdownOptions>
{
}

internal sealed class ValidateWorkerShutdownBudget(IOptions<ProcessRunnerOptions> runnerOptions)
  : IValidateOptions<WorkerShutdownOptions>
{
  public ValidateOptionsResult Validate(string? name, WorkerShutdownOptions options)
  {
    var runner = runnerOptions.Value;
    var budget = options.StopBudget(runner);
    if (budget < options.HostShutdownTimeout)
    {
      return ValidateOptionsResult.Success;
    }

    return ValidateOptionsResult.Fail(
      $"ShutdownJobWait ({options.ShutdownJobWait}) + KillGrace ({runner.KillGrace}) + " +
      $"CgroupDrainTimeout ({runner.CgroupDrainTimeout}) + reserve ({WorkerShutdownOptions.FinishReserve}) = {budget} " +
      $"must be less than HostShutdownTimeout ({options.HostShutdownTimeout}).");
  }
}
