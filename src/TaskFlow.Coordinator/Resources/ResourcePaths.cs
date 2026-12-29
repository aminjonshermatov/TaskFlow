using System.Text.RegularExpressions;

using TaskFlow.Contracts.Resources;

namespace TaskFlow.Coordinator.Resources;

public static partial class ResourcePaths
{
  public const string DefaultInputDirectory = ResourceLimits.DefaultInputPath;

  public static string? Error(string field, string? path)
  {
    if (string.IsNullOrEmpty(path))
    {
      return $"{field} must not be empty.";
    }
    if (path.Length > ResourceLimits.PathMaxLength)
    {
      return $"{field} must be at most {ResourceLimits.PathMaxLength} characters.";
    }
    if (path.StartsWith('/') || path.Contains('\\') || path.Any(char.IsControl))
    {
      return $"{field} must be relative to the working directory, without '\\' or control characters.";
    }
    if (path.Split('/').Any(segment => segment is "" or "." or ".."))
    {
      return $"{field} must not contain empty, '.' or '..' segments.";
    }
    return null;
  }

  public static bool Overlap(string a, string b) =>
    a == b || a.StartsWith(b + "/", StringComparison.Ordinal) || b.StartsWith(a + "/", StringComparison.Ordinal);

  public static string BaseName(string path) => path[(path.LastIndexOf('/') + 1)..];

  public static bool IsOutputName(string name) => OutputName().IsMatch(name);

  [GeneratedRegex("^[a-z0-9_-]{1,64}$")]
  private static partial Regex OutputName();
}
