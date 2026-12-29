namespace TaskFlow.Contracts.Runs;

public sealed record JobCompleted(Guid RunId, Guid JobId, string Status, IReadOnlyList<CompletedOutput>? Outputs = null);

public sealed record CompletedOutput(string Name, Guid ResourceId);
