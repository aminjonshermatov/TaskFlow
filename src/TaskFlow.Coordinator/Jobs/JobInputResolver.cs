using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Jobs;

public static class JobInputResolver
{
  public static async Task<(IReadOnlyList<(Guid ResourceId, string Path)> Inputs, string? Problem)> ResolveAsync(
    TaskFlowDbContext dbContext,
    IReadOnlyList<SubmitJobInput> inputs,
    IReadOnlyList<SubmitJobOutput> outputs,
    IReadOnlyList<string> parentTargets,
    IReadOnlyList<string> parentDirectories,
    CancellationToken ct)
  {
    List<(Guid ResourceId, string Path)> resolved =
      [.. inputs.Select(input => (input.ResourceId, input.Path ?? ResourcePaths.DefaultInputDirectory))];

    var ids = resolved.Select(input => input.ResourceId).Distinct().ToList();
    var resources = ids.Count == 0
      ? []
      : await dbContext.Resources
        .AsNoTracking()
        .Where(resource => ids.Contains(resource.Id))
        .Select(resource => new { resource.Id, resource.Status, resource.Files })
        .ToDictionaryAsync(resource => resource.Id, ct);
    if (ids.FirstOrDefault(id => !resources.ContainsKey(id)) is var missing && missing != Guid.Empty)
    {
      return ([], $"Resource {missing} does not exist.");
    }
    if (resources.Values.FirstOrDefault(resource => resource.Status != ResourceStatus.Ready) is { } notReady)
    {
      return ([], $"Resource {notReady.Id} is '{notReady.Status}'; only a ready resource can be an input.");
    }

    var files = resolved
      .SelectMany(input => resources[input.ResourceId].Files.Select(file => ResourceFiles.Under(input.Path, file)))
      .ToList();
    if (ResourceFiles.FirstConflict(files) is { } conflict)
    {
      return ([], $"Two inputs put '{conflict}' into the working directory, or one as a file and another as a directory.");
    }
    foreach (var target in parentTargets)
    {
      if (files.FirstOrDefault(file => ResourcePaths.Overlap(file, target)) is { } clash)
      {
        return ([], $"Input file '{clash}' is where an output of a parent goes ('{target}').");
      }
    }
    var directories = resolved.Select(input => input.Path).Concat(parentDirectories).ToList();
    foreach (var output in outputs)
    {
      if (directories.FirstOrDefault(directory => ResourcePaths.Overlap(directory, output.Path)) is { } directory)
      {
        return ([], $"Output path '{output.Path}' overlaps the input directory '{directory}'.");
      }
    }
    return (resolved, null);
  }
}
