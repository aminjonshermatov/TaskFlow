namespace TaskFlow.Contracts.Jobs;

public sealed record AttemptSandboxReleased(Guid JobId, int Attempt, DateTimeOffset ReleasedAt);
