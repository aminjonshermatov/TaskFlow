using Microsoft.Extensions.Options;

using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Workers;

public sealed record WorkerHttpResponse(
  string Id,
  string Host,
  int Slots,
  IReadOnlyList<Guid> RunningJobIds,
  WorkerLimitsHttpResponse? Limits,
  DateTimeOffset LastSeenAt)
{
  internal static WorkerHttpResponse FromDomain(Worker worker) =>
    new(worker.Id, worker.Host, worker.Slots, worker.RunningJobIds, WorkerLimitsHttpResponse.FromDomain(worker), worker.LastSeenAt);
}

public sealed record WorkerLimitsHttpResponse(int DefaultMemoryMiB, int MaxMemoryMiB, int DefaultCpuMillis, int MaxCpuMillis)
{
  internal static WorkerLimitsHttpResponse? FromDomain(Worker worker) =>
    worker is { DefaultMemoryMiB: { } defaultMemory, MaxMemoryMiB: { } maxMemory, DefaultCpuMillis: { } defaultCpu, MaxCpuMillis: { } maxCpu }
      ? new(defaultMemory, maxMemory, defaultCpu, maxCpu)
      : null;
}

internal static class WorkerEndpoints
{
  public static IEndpointRouteBuilder MapWorkerEndpoints(this IEndpointRouteBuilder endpoints)
  {
    endpoints.MapGet("/api/workers", ListAliveAsync)
      .WithTags("Workers")
      .WithName("ListWorkers")
      .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    return endpoints;
  }

  private static async Task<IReadOnlyList<WorkerHttpResponse>> ListAliveAsync(
    WorkerStore store, IOptions<WorkersOptions> options, TimeProvider timeProvider, CancellationToken ct)
  {
    var workers = await store.ListSeenAfterAsync(timeProvider.GetUtcNow() - options.Value.AliveWindow, ct);
    return [.. workers.Select(WorkerHttpResponse.FromDomain)];
  }
}
