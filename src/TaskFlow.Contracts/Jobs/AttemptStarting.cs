namespace TaskFlow.Contracts.Jobs;

public sealed record AttemptStarting(Guid JobId, int Attempt, string WorkerId);
