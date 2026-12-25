namespace TaskFlow.Contracts.Jobs;

public sealed record AttemptStartDecision(Guid JobId, int Attempt, AttemptStartVerdict Verdict);

public enum AttemptStartVerdict
{
  Start = 1,
  Canceled = 2,
  Stale = 3
}
