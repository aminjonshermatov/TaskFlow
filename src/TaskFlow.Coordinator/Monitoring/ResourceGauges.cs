using System.Diagnostics.Metrics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Resources;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Monitoring;

internal sealed record ResourceGroup(string Status, string CreatedBy, long Count, long Bytes);

internal sealed record ResourceSnapshot(DateTimeOffset TakenAt, IReadOnlyList<ResourceGroup> Groups, double CleanupLagSeconds);

internal sealed class ResourceSnapshotStore(TaskFlowDbContext dbContext)
{
  public async Task<ResourceSnapshot> ReadAsync(DateTimeOffset now, CancellationToken ct)
  {
    var groups = await dbContext.Resources
      .AsNoTracking()
      .GroupBy(resource => new { resource.Status, resource.CreatedByKind })
      .Select(group => new ResourceGroup(
        group.Key.Status,
        group.Key.CreatedByKind,
        group.LongCount(),
        group.Sum(resource => resource.Size ?? 0)))
      .ToListAsync(ct);

    var neededBy = dbContext.Set<JobInput>()
      .Join(dbContext.Jobs, input => input.JobId, job => job.CorrelationId, (input, job) => new { input.ResourceId, job.CurrentState })
      .Where(row => row.ResourceId != null && ResourceObjects.NotStartedJobStatuses.Contains(row.CurrentState))
      .Select(row => row.ResourceId!.Value);
    var oldestExpired = await dbContext.Resources
      .AsNoTracking()
      .Where(resource => resource.ExpiresAt < now && !neededBy.Contains(resource.Id))
      .MinAsync(resource => (DateTimeOffset?)resource.ExpiresAt, ct);

    var lag = oldestExpired is { } expiredAt ? Math.Max(0, (now - expiredAt).TotalSeconds) : 0;
    return new ResourceSnapshot(now, groups, lag);
  }
}

internal sealed class ResourceGauges
{
  public const string CountName = "taskflow.resources";
  public const string SizeName = "taskflow.resources.size";
  public const string CleanupLagName = "taskflow.resources.cleanup_lag";
  public const string StatusTag = "status";
  public const string CreatedByTag = "created_by";

  private readonly TimeProvider _timeProvider;
  private readonly TimeSpan _staleAfter;
  private ResourceSnapshot? _snapshot;

  public ResourceGauges(IMeterFactory meterFactory, IOptions<StateGaugesOptions> options, TimeProvider timeProvider)
  {
    _timeProvider = timeProvider;
    _staleAfter = options.Value.StaleAfter;

    var meter = meterFactory.Create(OtelConstants.TaskFlow);
    meter.CreateObservableGauge(
      CountName,
      () => ObserveGroups(group => group.Count),
      unit: "{resource}",
      description: "Resources by status and creator. Absent while the snapshot from Postgres is stale.");
    meter.CreateObservableGauge(
      SizeName,
      () => ObserveGroups(group => group.Bytes),
      unit: "By",
      description: "Size of resources by status and creator (declared size while pending). Absent while the snapshot from Postgres is stale.");
    meter.CreateObservableGauge(
      CleanupLagName,
      ObserveCleanupLag,
      unit: "s",
      description: "How long the oldest expired resource has been waiting for the cleanup; 0 when none. Absent while the snapshot from Postgres is stale.");
  }

  public void Update(ResourceSnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);

  private Measurement<double>[] ObserveCleanupLag() =>
    Fresh() is { } snapshot ? [new Measurement<double>(snapshot.CleanupLagSeconds)] : [];

  private Measurement<long>[] ObserveGroups(Func<ResourceGroup, long> value) =>
    Fresh() is { } snapshot
      ? [.. snapshot.Groups.Select(group => new Measurement<long>(
          value(group),
          new KeyValuePair<string, object?>(StatusTag, group.Status),
          new KeyValuePair<string, object?>(CreatedByTag, group.CreatedBy)))]
      : [];

  private ResourceSnapshot? Fresh()
  {
    var snapshot = Volatile.Read(ref _snapshot);
    return snapshot is null || _timeProvider.GetUtcNow() - snapshot.TakenAt > _staleAfter ? null : snapshot;
  }
}
