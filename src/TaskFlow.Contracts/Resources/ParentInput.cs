namespace TaskFlow.Contracts.Resources;

public sealed record ParentInput(string ParentKey, string Output, string ParentStatus, Guid? ResourceId)
{
  public const string Root = "inputs";

  public static string PathOf(string parentKey, string output) => $"{Root}/{parentKey}/{output}";
}

public sealed record ParentOrigin(string ParentKey, string Output, string ParentStatus);

public sealed record MissingInput(string Path, ParentOrigin Parent);
