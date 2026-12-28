namespace TaskFlow.Contracts.Runs;

public sealed record ResetJob(Guid JobId, bool Start);
