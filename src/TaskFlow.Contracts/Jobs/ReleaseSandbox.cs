namespace TaskFlow.Contracts.Jobs;

public sealed record ReleaseSandbox(Guid JobId, int Attempt);
