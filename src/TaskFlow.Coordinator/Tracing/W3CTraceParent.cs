using System.Diagnostics;

namespace TaskFlow.Coordinator.Tracing;

internal static class W3CTraceParent
{
  public static string? Format(Activity? activity) =>
    activity is { IdFormat: ActivityIdFormat.W3C }
      ? $"00-{activity.TraceId.ToHexString()}-{activity.SpanId.ToHexString()}-{(activity.Recorded ? "01" : "00")}"
      : null;

  public static bool TryParse(string? value, out ActivityContext context) =>
    ActivityContext.TryParse(value, traceState: null, isRemote: true, out context);
}
