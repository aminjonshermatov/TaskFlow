using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Logs;

internal interface ILogPumpFactory
{
  LogPump Start(Guid jobId, int attempt);
}

internal sealed class LogPumpFactory(
  ILogBatchPublisher publisher,
  IOptions<LogPumpOptions> options,
  TimeProvider timeProvider,
  ILogger<LogPump> logger) : ILogPumpFactory
{
  public LogPump Start(Guid jobId, int attempt) =>
    new(jobId, attempt, publisher, options.Value, timeProvider, logger);
}
