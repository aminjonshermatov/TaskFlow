using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Cancellation;

internal interface IAttemptKiller
{
  Task<bool> KillAsync(Guid jobId, int attempt, CancellationToken ct);
}

internal sealed class CgroupAttemptKiller(CgroupSubtree cgroups) : IAttemptKiller
{
  public Task<bool> KillAsync(Guid jobId, int attempt, CancellationToken ct) =>
    cgroups.KillAttemptAsync(jobId, attempt, ct);
}
