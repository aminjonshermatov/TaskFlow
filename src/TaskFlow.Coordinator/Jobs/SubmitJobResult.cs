using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Jobs;

public abstract record SubmitJobResult
{
  public sealed record Created(JobState Job) : SubmitJobResult;
  public sealed record Replayed(JobState Job) : SubmitJobResult;
  public sealed record FingerprintMismatch : SubmitJobResult;
  public sealed record InputsNotReady(string Reason) : SubmitJobResult;
}
