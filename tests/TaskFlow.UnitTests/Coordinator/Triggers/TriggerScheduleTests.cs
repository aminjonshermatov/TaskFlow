using TaskFlow.Coordinator.Triggers;

namespace TaskFlow.UnitTests.Coordinator.Triggers;

public sealed class TriggerScheduleTests
{
  private static TriggerSchedule Schedule(string cron, string zone = "UTC")
  {
    Assert.True(TriggerSchedule.TryParse(cron, zone, out var schedule, out var cronError, out var zoneError), cronError ?? zoneError);
    return schedule;
  }

  private static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value, null, System.Globalization.DateTimeStyles.AssumeUniversal);

  [Fact]
  public void Fires_at_the_local_time_of_its_zone()
  {
    var schedule = Schedule("0 9 * * *", "Europe/Moscow");

    Assert.Equal(Utc("2026-12-30T06:00:00Z"), schedule.NextAfter(Utc("2026-12-29T07:00:00Z")));
  }

  [Fact]
  public void A_time_that_does_not_exist_fires_at_the_first_moment_after_the_jump()
  {
    var schedule = Schedule("30 2 * * *", "America/New_York");

    Assert.Equal(Utc("2026-03-08T07:00:00Z"), schedule.NextAfter(Utc("2026-03-08T00:00:00Z")));
  }

  [Fact]
  public void A_time_that_happens_twice_fires_once_in_its_first_occurrence()
  {
    var schedule = Schedule("30 1 * * *", "America/New_York");

    Assert.Equal(
      [Utc("2026-11-01T05:30:00Z"), Utc("2026-11-02T06:30:00Z")],
      schedule.Upcoming(Utc("2026-11-01T00:00:00Z"), 2));
  }

  [Fact]
  public void After_a_pause_it_counts_the_missed_occurrences_and_moves_on_from_now()
  {
    var schedule = Schedule("* * * * *");

    var (next, missed) = schedule.Advance(Utc("2026-12-29T10:00:00Z"), Utc("2026-12-29T10:10:30Z"));

    Assert.Equal((Utc("2026-12-29T10:11:00Z"), 10), (next, missed));
    Assert.Equal((Utc("2026-12-29T10:01:00Z"), 0), schedule.Advance(Utc("2026-12-29T10:00:00Z"), Utc("2026-12-29T10:00:00Z")));
  }

  [Fact]
  public void Lists_the_next_five_occurrences()
  {
    var schedule = Schedule("*/15 * * * *");

    Assert.Equal(
      ["10:15", "10:30", "10:45", "11:00", "11:15"],
      schedule.Upcoming(Utc("2026-12-29T10:07:00Z"), 5).Select(time => time.UtcDateTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
  }

  [Theory]
  [InlineData("* * * *", "UTC", true, false)]
  [InlineData("0 0 * * * *", "UTC", true, false)]
  [InlineData("61 * * * *", "UTC", true, false)]
  [InlineData("0 9 * * *", "Mars/Olympus", false, true)]
  [InlineData("0 9 * * 1-5", "Asia/Tokyo", false, false)]
  public void Rejects_a_bad_cron_or_zone(string cron, string zone, bool cronBad, bool zoneBad)
  {
    var parsed = TriggerSchedule.TryParse(cron, zone, out _, out var cronError, out var zoneError);

    Assert.Equal((!cronBad && !zoneBad, cronBad, zoneBad), (parsed, cronError is not null, zoneError is not null));
  }
}
