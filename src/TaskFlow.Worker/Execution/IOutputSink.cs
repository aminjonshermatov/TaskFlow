namespace TaskFlow.Worker.Execution;

internal interface IOutputSink
{
  ValueTask WriteLineAsync(OutputStream stream, string line, CancellationToken ct);
}
