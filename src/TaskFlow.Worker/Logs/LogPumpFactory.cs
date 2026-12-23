using Microsoft.Extensions.Options;

using TaskFlow.Worker.Diagnostics;

namespace TaskFlow.Worker.Logs;

internal interface ILogPumpFactory
{
  LogPump Start(Guid jobId, int attempt);
}

internal sealed class LogPumpFactory(
  ILogBatchPublisher publisher,
  IOptions<LogPumpOptions> options,
  TimeProvider timeProvider,
  WorkerMetrics metrics,
  ILogger<LogPump> logger) : ILogPumpFactory
{
  public LogPump Start(Guid jobId, int attempt) =>
    new(jobId, attempt, publisher, options.Value, timeProvider, metrics, logger);
}
