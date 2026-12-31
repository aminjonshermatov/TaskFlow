namespace TaskFlow.Contracts.Terminals;

public static class TerminalQueues
{
  public const string Prefix = "terminal-";

  public static string Input(Guid sessionId) => $"{Prefix}{sessionId:N}-input";

  public static string Output(Guid sessionId) => $"{Prefix}{sessionId:N}-output";
}
