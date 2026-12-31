namespace TaskFlow.Contracts.Terminals;

public sealed record TerminalOutput(Guid SessionId, long Offset, byte[] Data);
