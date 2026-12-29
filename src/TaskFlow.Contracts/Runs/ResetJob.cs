using TaskFlow.Contracts.Resources;

namespace TaskFlow.Contracts.Runs;

public sealed record ResetJob(Guid JobId, bool Start, IReadOnlyList<ParentInput>? Inputs = null);
