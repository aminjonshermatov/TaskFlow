using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Worker.Execution;

internal sealed record ProcessRunResult(
  JobResult Result,
  int? ExitCode,
  string? Error);
