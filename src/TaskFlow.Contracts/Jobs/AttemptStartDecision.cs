using TaskFlow.Contracts.Resources;

namespace TaskFlow.Contracts.Jobs;

public sealed record AttemptStartDecision(
  Guid JobId,
  int Attempt,
  AttemptStartVerdict Verdict,
  IReadOnlyList<InputDownload>? Inputs = null,
  IReadOnlyList<OutputUpload>? Outputs = null,
  IReadOnlyList<MissingInput>? Missing = null);

public enum AttemptStartVerdict
{
  Start = 1,
  Canceled = 2,
  Stale = 3
}
