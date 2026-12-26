namespace TaskFlow.Contracts.Runs;

public sealed record RunStatusChanged(Guid RunId, string Status);
