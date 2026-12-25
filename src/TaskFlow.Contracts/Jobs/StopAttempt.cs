namespace TaskFlow.Contracts.Jobs;

public sealed record StopAttempt(Guid JobId, int Attempt);
