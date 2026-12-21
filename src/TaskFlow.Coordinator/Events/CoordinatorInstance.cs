using System.Globalization;

namespace TaskFlow.Coordinator.Events;

internal sealed record CoordinatorInstance(string Id)
{
  public static CoordinatorInstance Create() =>
    new(string.Create(CultureInfo.InvariantCulture, $"{Environment.MachineName}-{Random.Shared.Next():x8}"));
}
