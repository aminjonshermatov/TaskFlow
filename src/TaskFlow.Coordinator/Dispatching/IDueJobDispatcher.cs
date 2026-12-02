namespace TaskFlow.Coordinator.Dispatching;

internal interface IDueJobDispatcher
{
  Task<int> DispatchDueAsync(TimeSpan idleInTransactionSessionTimeout, int batchSize, CancellationToken ct);
}
