namespace TaskFlow.Contracts.Runs;

public static class RunLimits
{
  public const int MaxTasks = 500;
  public const int MaxEdges = 2_000;
  public const int TaskKeyMaxLength = 64;
}
