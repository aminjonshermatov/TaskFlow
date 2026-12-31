using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Runs;

public sealed record SubmitRunTaskCommand(
  string Key,
  SubmitJobCommand Job,
  IReadOnlyList<string> DependsOn,
  TriggerRule TriggerRule,
  IReadOnlyList<string>? ParentOutputs = null);

public sealed record SubmitRunCommand(string? Name, IReadOnlyList<SubmitRunTaskCommand> Tasks, JobPriority? Priority = null);

public sealed record RunOrigin(
  Guid? TriggerId = null,
  Guid? TemplateId = null,
  int? TemplateVersion = null,
  IReadOnlyDictionary<string, string>? Params = null)
{
  public static readonly RunOrigin Api = new();
}

public sealed record CreatedRun(RunState Run, IReadOnlyList<JobState> Tasks, IReadOnlyList<JobEdge> Edges, IReadOnlyList<RunTaskOutput> Outputs);

public abstract record SubmitRunResult
{
  public sealed record Created(Guid RunId, CreatedRun? Snapshot) : SubmitRunResult;
  public sealed record Replayed(Guid RunId) : SubmitRunResult;
  public sealed record FingerprintMismatch : SubmitRunResult;
  public sealed record InputsNotReady(string Reason) : SubmitRunResult;
}
