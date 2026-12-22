using TaskFlow.Contracts.Logs;

namespace TaskFlow.Coordinator.Jobs.Http;

internal static class LogStreamNames
{
  public const string Stdout = "stdout";
  public const string Stderr = "stderr";

  public static IReadOnlyList<string> All { get; } = [Stdout, Stderr];

  public static string ToName(LogStream stream) => stream switch
  {
    LogStream.Stdout => Stdout,
    LogStream.Stderr => Stderr,
    _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, null),
  };
}
