namespace TaskFlow.Contracts.Jobs;

public static class JobLimits
{
  public const int TimeoutSecondsMin = 1;
  public const int TimeoutSecondsMax = 24 * 60 * 60;

  public const int MaxAttemptsMin = 1;
  public const int MaxAttemptsMax = 10;

  public const int BackoffSecondsMin = 0;
  public const int BackoffSecondsMax = 60 * 60;

  public const int NameMaxLength = 100;
  public const int DescriptionMaxLength = 2000;
  public const int MaxTags = 7;
  public const int TagMaxLength = 32;
}
