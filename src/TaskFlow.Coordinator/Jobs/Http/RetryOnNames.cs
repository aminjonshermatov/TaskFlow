using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class RetryOnNames
{
  private static readonly (RetryOn Flag, string Name)[] Names =
  [
    (RetryOn.Lost, "lost"),
    (RetryOn.Failed, "failed"),
    (RetryOn.TimedOut, "timed_out"),
  ];

  public static IReadOnlyList<string> All { get; } = [.. Names.Select(entry => entry.Name)];

  public static RetryOn? Parse(string name)
  {
    foreach (var (flag, flagName) in Names)
    {
      if (flagName == name)
      {
        return flag;
      }
    }

    return null;
  }

  public static string[] ToNames(RetryOn retryOn) =>
      [.. Names.Where(entry => retryOn.HasFlag(entry.Flag)).Select(entry => entry.Name)];
}
