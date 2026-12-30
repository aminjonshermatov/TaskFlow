namespace TaskFlow.Worker.Execution.Terminals;

public sealed class TerminalUnavailableException : Exception
{
  public TerminalUnavailableException()
  {
  }

  public TerminalUnavailableException(string message) : base(message)
  {
  }

  public TerminalUnavailableException(string message, Exception innerException) : base(message, innerException)
  {
  }
}
