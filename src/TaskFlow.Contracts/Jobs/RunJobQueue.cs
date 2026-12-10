using System.Diagnostics.CodeAnalysis;

namespace TaskFlow.Contracts.Jobs;

[SuppressMessage(
  "Naming",
  "CA1711:Identifiers should not have incorrect suffix",
  Justification = "Constants")]
public static class RunJobQueue
{
  public static readonly TimeSpan ConsumerTimeout = TimeSpan.FromHours(25);
}
