namespace TaskFlow.Contracts.Jobs;

public static class JobLimits
{
  public const int TimeoutSecondsMin = 1;
  public const int TimeoutSecondsMax = 24 * 60 * 60;

  public const int MemoryMiBMin = 16;
  public const int MemoryMiBMax = 1024 * 1024;

  public const int CpuMillisMin = 100;
  public const int CpuMillisMax = 256_000;

  public const int HoldMinutesMin = 1;
  public const int HoldMinutesMax = 60;

  public const int PauseSecondsMax = 30 * 60;

  public const int MaxAttemptsMin = 1;
  public const int MaxAttemptsMax = 10;

  public const int BackoffSecondsMin = 0;
  public const int BackoffSecondsMax = 60 * 60;

  public const int NameMaxLength = 100;
  public const int DescriptionMaxLength = 2000;
  public const int MaxTags = 7;
  public const int TagMaxLength = 32;
}
