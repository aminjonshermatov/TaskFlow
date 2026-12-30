using System.Text.RegularExpressions;

namespace TaskFlow.Contracts.Jobs;

public static partial class JobParams
{
  public const string EnvironmentPrefix = "TASKFLOW_PARAM_";
  public const int NameMaxLength = 32;
  public const int ValueMaxLength = 1000;
  public const int MaxParams = 32;

  public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

  public static bool IsValidValue(string? value) =>
    value is not null && value.Length <= ValueMaxLength && !value.Contains('\0', StringComparison.Ordinal);

  [GeneratedRegex("^[a-z][a-z0-9_]{0,31}$")]
  private static partial Regex NamePattern();
}
