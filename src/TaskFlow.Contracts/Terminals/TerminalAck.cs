namespace TaskFlow.Contracts.Terminals;

public sealed record TerminalAck(Guid SessionId, long Offset);
