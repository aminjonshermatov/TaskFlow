using System.Diagnostics;

using TaskFlow.Coordinator.Tracing;

namespace TaskFlow.UnitTests.Coordinator.Tracing;

public sealed class W3CTraceParentTests
{
  [Fact]
  public void RecordedActivity_RoundTripsThroughTheString()
  {
    using var activity = new Activity("submit");
    activity.SetIdFormat(ActivityIdFormat.W3C);
    activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
    activity.Start();

    var value = W3CTraceParent.Format(activity);

    Assert.Equal($"00-{activity.TraceId.ToHexString()}-{activity.SpanId.ToHexString()}-01", value);
    Assert.True(W3CTraceParent.TryParse(value, out var context));
    Assert.Equal(activity.TraceId, context.TraceId);
    Assert.Equal(activity.SpanId, context.SpanId);
    Assert.Equal(ActivityTraceFlags.Recorded, context.TraceFlags);
    Assert.True(context.IsRemote);
  }

  [Fact]
  public void NotRecordedActivity_KeepsTheFlagOff()
  {
    using var activity = new Activity("submit");
    activity.SetIdFormat(ActivityIdFormat.W3C);
    activity.Start();

    Assert.EndsWith("-00", W3CTraceParent.Format(activity));
  }

  [Fact]
  public void NoActivity_GivesNull()
  {
    Assert.Null(W3CTraceParent.Format(null));
  }

  [Fact]
  public void HierarchicalActivity_GivesNull()
  {
    using var activity = new Activity("submit");
    activity.SetIdFormat(ActivityIdFormat.Hierarchical);
    activity.Start();

    Assert.Null(W3CTraceParent.Format(activity));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("garbage")]
  [InlineData("00-00000000000000000000000000000000-0000000000000000-01")]
  [InlineData("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331")]
  public void BrokenValue_IsNotParsed(string? value)
  {
    Assert.False(W3CTraceParent.TryParse(value, out var context));
    Assert.Equal(default, context);
  }
}
