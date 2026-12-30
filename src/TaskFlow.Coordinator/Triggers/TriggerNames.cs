namespace TaskFlow.Coordinator.Triggers;

public static class TriggerOverlap
{
  public const string Skip = "skip";
  public const string Allow = "allow";

  public static readonly IReadOnlyList<string> All = [Skip, Allow];
}

public static class TriggerKind
{
  public const string Job = "job";
  public const string Run = "run";
  public const string Template = "template";
}

public static class TriggerFireOutcome
{
  public const string Created = "created";
  public const string SkippedOverlap = "skipped_overlap";
  public const string Failed = "failed";
}

public static class TriggerLimits
{
  public const int MaxTriggers = 100;
  public const int UpcomingFires = 5;
  public const int ErrorMaxLength = 1000;
}
