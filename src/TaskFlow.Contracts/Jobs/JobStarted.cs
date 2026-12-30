namespace TaskFlow.Contracts.Jobs;

public sealed record JobStarted(
  Guid JobId, int Attempt, string WorkerId, DateTimeOffset StartedAt,
  int? MemoryMiB = null, int? CpuMillis = null);
