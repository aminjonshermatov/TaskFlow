namespace TaskFlow.Contracts.Terminals;

public enum TerminalCloseReason
{
  ShellExited = 1,
  AttemptFinished = 2,
  LimitReached = 3,
  Failed = 4,
  ClientClosed = 5,
}
