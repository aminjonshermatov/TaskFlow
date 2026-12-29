using System.Diagnostics.CodeAnalysis;

using Cronos;

namespace TaskFlow.Coordinator.Triggers;

public sealed class TriggerSchedule
{
  public const string DefaultTimeZone = "UTC";
  public const int MissedCountCap = 100_000;

  private readonly CronExpression _expression;
  private readonly TimeZoneInfo _zone;

  private TriggerSchedule(CronExpression expression, TimeZoneInfo zone)
  {
    _expression = expression;
    _zone = zone;
  }

  public static bool TryParse(
    string? cron,
    string? timeZone,
    [NotNullWhen(true)] out TriggerSchedule? schedule,
    out string? cronError,
    out string? timeZoneError)
  {
    schedule = null;
    cronError = null;
    timeZoneError = null;

    CronExpression? expression = null;
    if (string.IsNullOrWhiteSpace(cron))
    {
      cronError = "Cron is required: five fields, 'minute hour day month weekday'.";
    }
    else if (cron.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 5)
    {
      cronError = "Cron must have exactly five fields: 'minute hour day month weekday'.";
    }
    else
    {
      try
      {
        expression = CronExpression.Parse(cron, CronFormat.Standard);
      }
      catch (CronFormatException exception)
      {
        cronError = $"Cron is not valid: {exception.Message}";
      }
    }

    if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZone ?? DefaultTimeZone, out var zone))
    {
      timeZoneError = $"Unknown time zone '{timeZone}'. Use an IANA name such as 'Europe/Moscow' or 'UTC'.";
    }

    if (expression is null || zone is null)
    {
      return false;
    }
    schedule = new TriggerSchedule(expression, zone);
    return true;
  }

  public DateTimeOffset? NextAfter(DateTimeOffset instant) => _expression.GetNextOccurrence(instant, _zone)?.ToUniversalTime();

  public IReadOnlyList<DateTimeOffset> Upcoming(DateTimeOffset after, int count)
  {
    List<DateTimeOffset> upcoming = [];
    var cursor = after;
    while (upcoming.Count < count && NextAfter(cursor) is { } next)
    {
      upcoming.Add(next);
      cursor = next;
    }
    return upcoming;
  }

  public (DateTimeOffset? Next, int Missed) Advance(DateTimeOffset scheduledAt, DateTimeOffset now)
  {
    var missed = 0;
    if (now > scheduledAt)
    {
      missed = _expression
        .GetOccurrences(scheduledAt, now, _zone, fromInclusive: false, toInclusive: true)
        .Take(MissedCountCap)
        .Count();
    }
    return (NextAfter(now > scheduledAt ? now : scheduledAt), missed);
  }
}
