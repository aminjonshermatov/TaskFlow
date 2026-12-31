using TaskFlow.Contracts.Resources;

namespace TaskFlow.Contracts.Jobs;

public sealed record JobFinished(
  Guid JobId,
  int Attempt,
  string WorkerId,
  JobResult Result,
  int? ExitCode,
  string? Error,
  DateTimeOffset FinishedAt,
  IReadOnlyList<UploadedOutput>? Outputs = null,
  DateTimeOffset? SandboxHeldUntil = null,
  bool SandboxHoldRefused = false);
