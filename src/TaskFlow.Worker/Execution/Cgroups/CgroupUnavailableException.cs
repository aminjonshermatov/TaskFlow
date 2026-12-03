namespace TaskFlow.Worker.Execution.Cgroups;

public sealed class CgroupUnavailableException : Exception
{
  public CgroupUnavailableException()
  {
  }

  public CgroupUnavailableException(string message) : base(message)
  {
  }

  public CgroupUnavailableException(string message, Exception innerException) : base(message, innerException)
  {
  }
}
