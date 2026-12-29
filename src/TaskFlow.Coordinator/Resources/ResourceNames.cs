using TaskFlow.Coordinator.Jobs;

namespace TaskFlow.Coordinator.Resources;

public static class ResourceStatus
{
  public const string Pending = "pending";
  public const string Ready = "ready";
  public const string Failed = "failed";

  public static readonly IReadOnlyList<string> All = [Pending, Ready, Failed];
}

public static class ResourceKindNames
{
  public const string File = "file";
  public const string Directory = "directory";

  public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { File, Directory };
}

public static class ResourceCreator
{
  public const string User = "user";
  public const string Job = "job";

  public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { User, Job };
}

internal static class ResourceObjects
{
  public static string KeyOf(Guid resourceId) => $"resources/{resourceId}";

  public static readonly string[] NotStartedJobStatuses =
    [JobStatus.Blocked, JobStatus.Scheduled, JobStatus.Queued, JobStatus.Retrying];
}
