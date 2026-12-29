using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;

namespace TaskFlow.Worker.Execution;

internal sealed record ProcessRunResult(
  JobResult Result,
  int? ExitCode,
  string? Error)
{
  public string? InputsError { get; init; }

  public bool InputsConflict { get; init; }

  public IReadOnlyList<UploadedOutput>? Outputs { get; init; }
}
