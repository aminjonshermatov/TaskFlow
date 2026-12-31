namespace TaskFlow.Contracts.Terminals;

public sealed record TerminalResize(Guid SessionId, int Columns, int Rows);
