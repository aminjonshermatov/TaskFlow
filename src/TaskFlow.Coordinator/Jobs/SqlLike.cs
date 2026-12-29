namespace TaskFlow.Coordinator.Jobs;

internal static class SqlLike
{
  public const string EscapeCharacter = @"\";

  public static string Contains(string value) => $"%{Escape(value)}%";

  private static string Escape(string value) =>
    value.Replace(@"\", @"\\", StringComparison.Ordinal)
      .Replace("%", @"\%", StringComparison.Ordinal)
      .Replace("_", @"\_", StringComparison.Ordinal);
}
