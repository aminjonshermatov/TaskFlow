namespace TaskFlow.Coordinator.Jobs;

internal static class PostgresTime
{
  public static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
    value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));

  public static DateTimeOffset StartAt(DateTimeOffset? requested, DateTimeOffset now) =>
    TruncateToMicroseconds(requested >= now ? requested.Value : now).ToUniversalTime();
}
