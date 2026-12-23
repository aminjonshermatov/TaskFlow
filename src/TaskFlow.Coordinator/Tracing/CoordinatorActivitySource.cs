using System.Diagnostics;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Tracing;

internal static class CoordinatorActivitySource
{
  public static readonly ActivitySource Instance = new(OtelConstants.TaskFlow);
}
