namespace TaskFlow.Contracts.Jobs;

public sealed record ResumeAttempt(Guid JobId, int Attempt);
