namespace TaskFlow.Contracts.Terminals;

public sealed record TerminalClosed(Guid SessionId, TerminalCloseReason Reason);
