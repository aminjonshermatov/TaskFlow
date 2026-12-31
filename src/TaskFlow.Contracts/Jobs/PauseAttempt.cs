namespace TaskFlow.Contracts.Jobs;

public sealed record PauseAttempt(Guid JobId, int Attempt);
