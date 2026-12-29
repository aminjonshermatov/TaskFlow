using Microsoft.EntityFrameworkCore;

using TaskFlow.Coordinator.Resources;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Jobs;

public static class JobInputResolver
{
  public static async Task<(IReadOnlyList<(Guid ResourceId, string Path)> Inputs, string? Problem)> ResolveAsync(
    TaskFlowDbContext dbContext,
    IReadOnlyList<SubmitJobInput> inputs,
    IReadOnlyList<SubmitJobOutput> outputs,
    IReadOnlyList<string> reservedPaths,
    CancellationToken ct)
  {
    if (inputs.Count == 0)
    {
      return ([], OverlapProblem([], outputs, reservedPaths));
    }

    var ids = inputs.Select(input => input.ResourceId).Distinct().ToList();
    var resources = await dbContext.Resources
      .AsNoTracking()
      .Where(resource => ids.Contains(resource.Id))
      .Select(resource => new { resource.Id, resource.Name, resource.Status })
      .ToDictionaryAsync(resource => resource.Id, ct);
    if (ids.FirstOrDefault(id => !resources.ContainsKey(id)) is var missing && missing != Guid.Empty)
    {
      return ([], $"Resource {missing} does not exist.");
    }
    if (resources.Values.FirstOrDefault(resource => resource.Status != ResourceStatus.Ready) is { } notReady)
    {
      return ([], $"Resource {notReady.Id} is '{notReady.Status}'; only a ready resource can be an input.");
    }

    List<(Guid ResourceId, string Path)> resolved = [];
    foreach (var input in inputs)
    {
      var path = input.Path ?? ResourcePaths.DefaultInputPath(resources[input.ResourceId].Name);
      if (resolved.Find(other => ResourcePaths.Overlap(other.Path, path)) is { Path: not null } other)
      {
        return ([], $"Input path '{path}' overlaps the input path '{other.Path}'; set the paths explicitly.");
      }
      resolved.Add((input.ResourceId, path));
    }
    return OverlapProblem(resolved, outputs, reservedPaths) is { } problem ? ([], problem) : (resolved, null);
  }

  private static string? OverlapProblem(
    IReadOnlyList<(Guid ResourceId, string Path)> inputs,
    IReadOnlyList<SubmitJobOutput> outputs,
    IReadOnlyList<string> reservedPaths)
  {
    foreach (var reserved in reservedPaths)
    {
      if (inputs.FirstOrDefault(input => ResourcePaths.Overlap(input.Path, reserved)) is { Path: not null } input)
      {
        return $"Input path '{input.Path}' overlaps the path '{reserved}' of an input from a parent.";
      }
    }
    if (outputs.FirstOrDefault(output => inputs.Any(input => ResourcePaths.Overlap(input.Path, output.Path))) is { } clash)
    {
      return $"Output path '{clash.Path}' overlaps an input path.";
    }
    return null;
  }
}
