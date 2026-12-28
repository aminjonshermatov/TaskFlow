using Microsoft.Extensions.Diagnostics.HealthChecks;

using TaskFlow.Persistence.Storage;

namespace TaskFlow.Coordinator.Bootstrap;

internal sealed class StorageHealthCheck(IObjectStorage storage) : IHealthCheck
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

  public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(Timeout);
    try
    {
      return await storage.IsAvailableAsync(timeout.Token)
        ? HealthCheckResult.Healthy()
        : new HealthCheckResult(context.Registration.FailureStatus, "The storage bucket is not reachable.");
    }
    catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
    {
      return new HealthCheckResult(context.Registration.FailureStatus, "The storage did not answer in time.");
    }
  }
}
