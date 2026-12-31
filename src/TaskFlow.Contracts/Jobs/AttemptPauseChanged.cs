namespace TaskFlow.Contracts.Jobs;

public sealed record AttemptPauseChanged(
  Guid JobId,
  int Attempt,
  int Revision,
  DateTimeOffset? PausedAt,
  DateTimeOffset? PausedUntil,
  int PausedSeconds);
