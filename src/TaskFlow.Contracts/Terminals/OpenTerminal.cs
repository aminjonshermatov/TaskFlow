namespace TaskFlow.Contracts.Terminals;

public sealed record OpenTerminal(Guid SessionId, Guid JobId, int Attempt, int Columns, int Rows, Uri Output);
