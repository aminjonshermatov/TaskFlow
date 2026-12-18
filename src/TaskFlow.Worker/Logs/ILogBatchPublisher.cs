using TaskFlow.Contracts.Logs;

namespace TaskFlow.Worker.Logs;

internal interface ILogBatchPublisher
{
  ValueTask<Task<bool>> SendAsync(LogBatch batch, CancellationToken ct);
}
