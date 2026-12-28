namespace TaskFlow.Contracts.Resources;

public static class ResourceLimits
{
  public const long MaxSizeBytes = 1L << 30;
  public const int NameMaxLength = 100;
  public const int TtlDaysMin = 1;
  public const int TtlDaysMax = 365;
  public const int TtlDaysDefault = 7;
}
