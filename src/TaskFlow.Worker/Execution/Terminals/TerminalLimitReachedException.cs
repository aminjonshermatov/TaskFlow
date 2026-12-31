namespace TaskFlow.Worker.Execution.Terminals;

public sealed class TerminalLimitReachedException : Exception
{
  public TerminalLimitReachedException()
  {
  }

  public TerminalLimitReachedException(string message) : base(message)
  {
  }

  public TerminalLimitReachedException(string message, Exception innerException) : base(message, innerException)
  {
  }
}
