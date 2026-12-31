namespace TaskFlow.Contracts.Terminals;

public sealed record AttemptTerminalOpened(Guid JobId, int Attempt, DateTimeOffset OpenedAt);
