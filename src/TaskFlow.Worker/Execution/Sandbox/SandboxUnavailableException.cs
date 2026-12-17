namespace TaskFlow.Worker.Execution.Sandbox;

public sealed class SandboxUnavailableException : Exception
{
  public SandboxUnavailableException()
  {
  }

  public SandboxUnavailableException(string message) : base(message)
  {
  }

  public SandboxUnavailableException(string message, Exception innerException) : base(message, innerException)
  {
  }
}
