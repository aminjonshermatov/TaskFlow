namespace TaskFlow.Contracts.Runs;

public sealed record RetryRunTask(Guid RunId, Guid JobId, int Attempt, RetryDownstream Downstream);
