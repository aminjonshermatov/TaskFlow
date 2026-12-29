using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Contracts.Runs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.Coordinator.Resources;

public sealed record AttemptResources(
  IReadOnlyList<InputDownload> Inputs,
  IReadOnlyList<OutputUpload> Outputs,
  IReadOnlyList<MissingInput> Missing)
{
  public static readonly AttemptResources None = new([], [], []);
}

public interface IJobResources
{
  Task<AttemptResources> PrepareAttemptAsync(JobState job, CancellationToken ct);

  Task CompleteOutputsAsync(JobState job, JobFinished finished, CancellationToken ct);

  Task ExpireEarlierOutputsAsync(JobState job, CancellationToken ct);

  Task<IReadOnlyList<CompletedOutput>> ReadyOutputsAsync(JobState job, CancellationToken ct);
}

internal sealed class JobResources(
  TaskFlowDbContext dbContext,
  IObjectStorage storage,
  IOptions<ResourceOptions> options,
  TimeProvider timeProvider) : IJobResources
{
  public async Task<AttemptResources> PrepareAttemptAsync(JobState job, CancellationToken ct)
  {
    if (job.Inputs.Count == 0 && job.Outputs.Count == 0)
    {
      return AttemptResources.None;
    }

    var now = timeProvider.GetUtcNow();
    var validFor = TimeSpan.FromSeconds(job.TimeoutSeconds) + options.Value.AttemptTransferWindow;

    List<Guid> ids = [.. job.Inputs.Where(input => input.ResourceId is not null).Select(input => input.ResourceId!.Value)];
    var ready = await dbContext.Resources
      .AsNoTracking()
      .Where(resource => ids.Contains(resource.Id) && resource.Status == ResourceStatus.Ready)
      .ToDictionaryAsync(resource => resource.Id, ct);
    List<InputDownload> inputs = [];
    List<MissingInput> missing = [];
    foreach (var input in job.Inputs.OrderBy(input => input.Path, StringComparer.Ordinal))
    {
      var parent = input.ParentKey is { } parentKey
        ? new ParentOrigin(parentKey, input.OutputName!, input.ParentStatus!)
        : null;
      if (input.ResourceId is { } id && ready.TryGetValue(id, out var resource))
      {
        var url = await storage.PresignAsync(ResourceObjects.KeyOf(resource.Id), StorageAccess.Read, validFor);
        inputs.Add(new InputDownload(resource.Id, input.Path, KindOf(resource.Kind), resource.Sha256!, url, resource.Name, parent));
      }
      else if (parent is not null)
      {
        missing.Add(new MissingInput(input.Path, parent));
      }
    }

    var existing = await dbContext.Resources
      .Where(resource => resource.CreatedByKind == ResourceCreator.Job
        && resource.CreatedByJobId == job.CorrelationId
        && resource.CreatedByAttempt == job.CurrentAttempt)
      .ToDictionaryAsync(resource => resource.OutputName!, StringComparer.Ordinal, ct);
    List<OutputUpload> outputs = [];
    foreach (var output in job.Outputs)
    {
      if (!existing.TryGetValue(output.Name, out var resource))
      {
        resource = new Resource
        {
          Id = Guid.CreateVersion7(now),
          Name = output.Name,
          Kind = ResourceKindNames.File,
          Status = ResourceStatus.Pending,
          CreatedByKind = ResourceCreator.Job,
          CreatedByJobId = job.CorrelationId,
          CreatedByAttempt = job.CurrentAttempt,
          OutputName = output.Name,
          CreatedAt = now,
          ExpiresAt = now.AddDays(ResourceLimits.OutputTtlDays),
        };
        dbContext.Resources.Add(resource);
      }
      var url = await storage.PresignAsync(ResourceObjects.KeyOf(resource.Id), StorageAccess.Write, validFor);
      outputs.Add(new OutputUpload(output.Name, output.Path, resource.Id, url));
    }

    return new AttemptResources(inputs, outputs, missing);
  }

  public async Task CompleteOutputsAsync(JobState job, JobFinished finished, CancellationToken ct)
  {
    if (job.Outputs.Count == 0)
    {
      return;
    }

    var now = timeProvider.GetUtcNow();
    var uploaded = (finished.Outputs ?? []).ToDictionary(output => output.ResourceId);
    var resources = await dbContext.Resources
      .Where(resource => resource.CreatedByKind == ResourceCreator.Job
        && resource.CreatedByJobId == job.CorrelationId
        && resource.CreatedByAttempt == finished.Attempt
        && resource.Status == ResourceStatus.Pending)
      .ToListAsync(ct);

    foreach (var resource in resources)
    {
      if (!uploaded.TryGetValue(resource.Id, out var output) || output.Name != resource.OutputName)
      {
        resource.ExpiresAt = now;
        continue;
      }
      if (output.Error is not null)
      {
        resource.Status = ResourceStatus.Failed;
        continue;
      }

      var stored = await storage.GetInfoAsync(ResourceObjects.KeyOf(resource.Id), ct);
      var matches = stored is not null
        && stored.Size == output.Size
        && IsSha256Hex(output.Sha256)
        && (stored.Sha256Base64 is null || stored.Sha256Base64 == Convert.ToBase64String(Convert.FromHexString(output.Sha256)));
      if (!matches)
      {
        resource.Status = ResourceStatus.Failed;
        continue;
      }

      resource.Status = ResourceStatus.Ready;
      resource.Kind = output.Kind == ResourceKind.Directory ? ResourceKindNames.Directory : ResourceKindNames.File;
      resource.Size = output.Size;
      resource.Sha256 = output.Sha256;
    }
  }

  public Task ExpireEarlierOutputsAsync(JobState job, CancellationToken ct)
  {
    if (job.Outputs.Count == 0 || job.CurrentAttempt <= 1)
    {
      return Task.CompletedTask;
    }

    var now = timeProvider.GetUtcNow();
    return dbContext.Resources
      .Where(resource => resource.CreatedByKind == ResourceCreator.Job
        && resource.CreatedByJobId == job.CorrelationId
        && resource.CreatedByAttempt < job.CurrentAttempt
        && resource.ExpiresAt > now)
      .ExecuteUpdateAsync(set => set.SetProperty(resource => resource.ExpiresAt, now), ct);
  }

  public async Task<IReadOnlyList<CompletedOutput>> ReadyOutputsAsync(JobState job, CancellationToken ct)
  {
    if (job.Outputs.Count == 0 || job.CurrentAttempt == 0)
    {
      return [];
    }

    var resources = await dbContext.Resources
      .Where(resource => resource.CreatedByKind == ResourceCreator.Job
        && resource.CreatedByJobId == job.CorrelationId
        && resource.CreatedByAttempt == job.CurrentAttempt)
      .ToListAsync(ct);
    return [.. resources
      .Where(resource => resource.Status == ResourceStatus.Ready)
      .OrderBy(resource => resource.OutputName, StringComparer.Ordinal)
      .Select(resource => new CompletedOutput(resource.OutputName!, resource.Id))];
  }

  private static ResourceKind KindOf(string kind) =>
    kind == ResourceKindNames.Directory ? ResourceKind.Directory : ResourceKind.File;

  private static bool IsSha256Hex(string value) =>
    value.Length == 64 && value.All(c => char.IsAsciiHexDigitLower(c) || char.IsAsciiDigit(c));
}
