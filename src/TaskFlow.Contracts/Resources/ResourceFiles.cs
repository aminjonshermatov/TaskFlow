namespace TaskFlow.Contracts.Resources;

public static class ResourceFiles
{
  public static string Under(string directory, string file) => $"{directory}/{file}";

  public static string? FirstConflict(IEnumerable<string> paths)
  {
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var all = paths.ToList();
    foreach (var path in all)
    {
      if (!seen.Add(path))
      {
        return path;
      }
    }
    foreach (var path in all)
    {
      for (var slash = path.IndexOf('/', StringComparison.Ordinal); slash > 0; slash = path.IndexOf('/', slash + 1))
      {
        if (seen.Contains(path[..slash]))
        {
          return path[..slash];
        }
      }
    }
    return null;
  }
}
