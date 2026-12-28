namespace TaskFlow.Contracts.Jobs;

public sealed record JobStatusChanged(Guid JobId, string Status, int Attempt, Guid? RunId = null, int Reopens = 0);
