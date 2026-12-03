namespace TaskFlow.Worker.Execution;

internal sealed partial class LoggerOutputSink(ILogger<LoggerOutputSink> logger) : IOutputSink
{
  public ValueTask WriteLineAsync(OutputStream stream, string line, CancellationToken ct)
  {
    LogLine(stream, line);
    return ValueTask.CompletedTask;
  }

  [LoggerMessage(1, LogLevel.Debug, "[{Stream}] {Line}")]
  private partial void LogLine(OutputStream stream, string line);
}
