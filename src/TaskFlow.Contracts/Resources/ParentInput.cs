namespace TaskFlow.Contracts.Resources;

public sealed record ParentInput(string ParentKey, string Output, string ParentStatus, Guid? ResourceId)
{
  public static string DirectoryOf(string parentKey) => $"{ResourceLimits.DefaultInputPath}/{parentKey}";
}

public sealed record ParentOrigin(string ParentKey, string Output, string ParentStatus);

public sealed record MissingInput(string Path, ParentOrigin Parent);
