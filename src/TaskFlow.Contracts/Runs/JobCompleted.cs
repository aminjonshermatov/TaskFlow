namespace TaskFlow.Contracts.Runs;

public sealed record JobCompleted(Guid RunId, Guid JobId, string Status);
