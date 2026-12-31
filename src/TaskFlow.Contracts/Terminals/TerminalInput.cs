namespace TaskFlow.Contracts.Terminals;

public sealed record TerminalInput(Guid SessionId, long Offset, byte[] Data);
