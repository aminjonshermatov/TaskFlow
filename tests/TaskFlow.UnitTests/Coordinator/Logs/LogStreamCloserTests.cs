using Microsoft.Extensions.Time.Testing;

using TaskFlow.Coordinator.Logs;

namespace TaskFlow.UnitTests.Coordinator.Logs;

public sealed class LogStreamCloserTests
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

  private readonly FakeTimeProvider _time = new();

  private LogStreamCloser Create() => new(_time, Timeout);

  [Fact]
  public void Running_job_stays_open()
  {
    var closer = Create();

    closer.OnStatus("running", 1);
    closer.OnMarker(1);

    Assert.Equal(LogStreamEnd.None, closer.Decide());
    Assert.Null(closer.UntilTimeout);
  }

  [Fact]
  public void Marker_then_terminal_status_completes()
  {
    var closer = Create();

    closer.OnMarker(1);
    closer.OnStatus("succeeded", 1);

    Assert.Equal(LogStreamEnd.Completed, closer.Decide());
    Assert.Equal("succeeded", closer.Status);
  }

  [Fact]
  public void Terminal_status_then_marker_completes()
  {
    var closer = Create();

    closer.OnStatus("failed", 1);
    Assert.Equal(LogStreamEnd.None, closer.Decide());

    closer.OnMarker(1);
    Assert.Equal(LogStreamEnd.Completed, closer.Decide());
  }

  [Fact]
  public void Marker_of_an_earlier_attempt_does_not_close_a_retried_job()
  {
    var closer = Create();

    closer.OnMarker(1);
    closer.OnStatus("retrying", 1);
    Assert.Equal(LogStreamEnd.None, closer.Decide());

    closer.OnStatus("failed", 2);
    Assert.Equal(LogStreamEnd.None, closer.Decide());

    closer.OnMarker(2);
    Assert.Equal(LogStreamEnd.Completed, closer.Decide());
  }

  [Fact]
  public void Terminal_without_attempts_completes_at_once()
  {
    var closer = Create();

    closer.OnStatus("canceled", 0);

    Assert.Equal(LogStreamEnd.Completed, closer.Decide());
  }

  [Fact]
  public void Terminal_without_marker_times_out_exactly_after_the_timeout()
  {
    var closer = Create();
    closer.OnStatus("lost", 1);

    _time.Advance(Timeout - TimeSpan.FromMilliseconds(1));
    Assert.Equal(LogStreamEnd.None, closer.Decide());
    Assert.Equal(TimeSpan.FromMilliseconds(1), closer.UntilTimeout);

    _time.Advance(TimeSpan.FromMilliseconds(1));
    Assert.Equal(LogStreamEnd.Timeout, closer.Decide());
  }

  [Fact]
  public void Statuses_after_the_terminal_one_are_ignored()
  {
    var closer = Create();

    closer.OnStatus("succeeded", 1);
    closer.OnStatus("running", 1);
    closer.OnMarker(1);

    Assert.Equal(LogStreamEnd.Completed, closer.Decide());
    Assert.Equal("succeeded", closer.Status);
  }
}
