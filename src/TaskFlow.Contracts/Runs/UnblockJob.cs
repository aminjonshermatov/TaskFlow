using TaskFlow.Contracts.Resources;

namespace TaskFlow.Contracts.Runs;

public sealed record UnblockJob(Guid JobId, IReadOnlyList<ParentInput>? Inputs = null);
