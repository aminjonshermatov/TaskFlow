namespace TaskFlow.Contracts.Jobs;

public sealed record RetryJob(Guid JobId, int Attempt);
