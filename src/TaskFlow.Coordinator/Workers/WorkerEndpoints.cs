using Microsoft.Extensions.Options;

namespace TaskFlow.Coordinator.Workers;

public sealed record WorkerHttpResponse(string Id, string Host, int Slots, IReadOnlyList<Guid> RunningJobIds, DateTimeOffset LastSeenAt);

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
    return [.. workers.Select(w => new WorkerHttpResponse(w.Id, w.Host, w.Slots, w.RunningJobIds, w.LastSeenAt))];
  }
}
