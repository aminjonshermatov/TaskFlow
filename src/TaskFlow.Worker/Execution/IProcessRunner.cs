namespace TaskFlow.Worker.Execution;

internal interface IProcessRunner
{
  Task<ProcessRunResult> RunAsync(
    ProcessRunRequest request,
    IOutputSink output,
    CancellationToken ct,
    CancellationToken kill = default);
}
