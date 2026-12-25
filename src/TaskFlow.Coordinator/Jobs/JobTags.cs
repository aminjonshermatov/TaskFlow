using System.Text.RegularExpressions;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Coordinator.Jobs;

public static partial class JobTags
{
  public const string FormatDescription = "lowercase letters, digits, '.', '_' or '-', starting with a letter or digit, at most 32 characters";

  public const string FragmentDescription = "lowercase letters, digits, '.', '_' or '-', at most 32 characters";

  public static bool IsValid(string? tag) => tag is not null && TagPattern().IsMatch(tag);

  public static bool IsValidFragment(string fragment) => FragmentPattern().IsMatch(fragment);

  public static string? Validate(IReadOnlyCollection<string> tags)
  {
    if (tags.Count > JobLimits.MaxTags)
    {
      return $"At most {JobLimits.MaxTags} tags are allowed.";
    }

    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var tag in tags)
    {
      if (!IsValid(tag))
      {
        return $"Invalid tag '{tag}': {FormatDescription}.";
      }
      if (!seen.Add(tag))
      {
        return $"Duplicate tag '{tag}'.";
      }
    }
    return null;
  }

  [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,31}$", RegexOptions.CultureInvariant)]
  private static partial Regex TagPattern();

  [GeneratedRegex("^[a-z0-9._-]{1,32}$", RegexOptions.CultureInvariant)]
  private static partial Regex FragmentPattern();
}
