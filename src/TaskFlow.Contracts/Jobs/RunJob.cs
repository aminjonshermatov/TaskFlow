namespace TaskFlow.Contracts.Jobs;

public sealed record RunJob(
  Guid JobId,
  int Attempt,
  string Command,
  int TimeoutSeconds,
  bool UsesResources = false,
  IReadOnlyDictionary<string, string>? Params = null,
  int? MemoryMiB = null,
  int? CpuMillis = null,
  SandboxHold? Hold = null);
