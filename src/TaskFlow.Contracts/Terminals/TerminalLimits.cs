namespace TaskFlow.Contracts.Terminals;

public static class TerminalLimits
{
  public const int MaxChunkBytes = 16 * 1024;
  public const int OutputWindowBytes = 256 * 1024;
  public const int AckEveryBytes = OutputWindowBytes / 4;
  public const int MinSize = 1;
  public const int MaxSize = 1000;

  public static readonly TimeSpan TailTimeout = TimeSpan.FromSeconds(5);

  public static bool IsSize(int value) => value is >= MinSize and <= MaxSize;
}
