namespace TaskFlow.Contracts.Jobs;

public sealed record AttemptOverdue(Guid JobId, int Attempt);
