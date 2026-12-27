using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Runs;

public sealed record SubmitRunTaskCommand(string Key, SubmitJobCommand Job, IReadOnlyList<string> DependsOn, TriggerRule TriggerRule);

public sealed record SubmitRunCommand(string? Name, IReadOnlyList<SubmitRunTaskCommand> Tasks);

public sealed record CreatedRun(RunState Run, IReadOnlyList<JobState> Tasks, IReadOnlyList<JobEdge> Edges);

public abstract record SubmitRunResult
{
  public sealed record Created(Guid RunId, CreatedRun? Snapshot) : SubmitRunResult;
  public sealed record Replayed(Guid RunId) : SubmitRunResult;
  public sealed record FingerprintMismatch : SubmitRunResult;
}
