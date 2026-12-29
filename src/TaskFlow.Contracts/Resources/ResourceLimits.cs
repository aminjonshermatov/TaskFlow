namespace TaskFlow.Contracts.Resources;

public static class ResourceLimits
{
  public const long MaxSizeBytes = 1L << 30;
  public const int NameMaxLength = 100;
  public const int TtlDaysMin = 1;
  public const int TtlDaysMax = 365;
  public const int TtlDaysDefault = 7;

  public const int MaxInputsPerJob = 16;
  public const int MaxOutputsPerJob = 8;
  public const int PathMaxLength = 255;
  public const int OutputNameMaxLength = 64;
  public const int OutputTtlDays = 7;
  public const int MaxFiles = 10_000;
  public const string DefaultInputPath = "inputs";
}
