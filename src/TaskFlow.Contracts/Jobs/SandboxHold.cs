namespace TaskFlow.Contracts.Jobs;

public sealed record SandboxHold(int Minutes, IReadOnlyList<JobResult> Results);
