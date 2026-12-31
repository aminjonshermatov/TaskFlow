namespace TaskFlow.Contracts.Terminals;

public sealed record TerminalReady(Guid SessionId, Uri Input);
