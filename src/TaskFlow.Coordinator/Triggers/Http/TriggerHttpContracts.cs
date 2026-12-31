using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Triggers.Http;

public sealed record TriggerHttpRequest(
  string Cron,
  [property: MaxLength(JobLimits.NameMaxLength)]
  string? Name = null,
  string? TimeZone = null,
  string? Overlap = null,
  bool? Paused = null,
  SubmitJobHttpRequest? Job = null,
  SubmitRunHttpRequest? Run = null,
  TemplateTriggerHttpRequest? Template = null)
{
  public static bool TryParseSchedule(
    string? cron,
    string? timeZone,
    Dictionary<string, string[]> errors,
    [NotNullWhen(true)] out TriggerSchedule? schedule)
  {
    ArgumentNullException.ThrowIfNull(errors);
    if (TriggerSchedule.TryParse(cron, timeZone, out schedule, out var cronError, out var zoneError))
    {
      return true;
    }
    if (cronError is not null)
    {
      errors["Cron"] = [cronError];
    }
    if (zoneError is not null)
    {
      errors["TimeZone"] = [zoneError];
    }
    return false;
  }

  public static bool TryValidate(
    TriggerHttpRequest request,
    [NotNullWhen(true)] out TriggerSchedule? schedule,
    [NotNullWhen(false)] out Dictionary<string, string[]>? errors)
  {
    errors = [];
    if (SubmitJobHttpRequest.TextError("Name", request.Name, JobLimits.NameMaxLength, allowLineBreaks: false) is { } nameError)
    {
      errors["Name"] = [nameError];
    }

    TryParseSchedule(request.Cron, request.TimeZone, errors, out schedule);

    if (request.Overlap is { } overlap && !TriggerOverlap.All.Contains(overlap))
    {
      errors["Overlap"] = [$"Unknown overlap '{overlap}'. Allowed: {string.Join(", ", TriggerOverlap.All)}."];
    }

    var bodies = (request.Job is null ? 0 : 1) + (request.Run is null ? 0 : 1) + (request.Template is null ? 0 : 1);
    if (bodies != 1)
    {
      errors["Job"] = ["Set exactly one of job, run and template: what the trigger starts."];
    }
    else
    {
      switch (request)
      {
        case { Template: { } template }:
          if (template.Version is < 1)
          {
            errors["Template.Version"] = ["Version starts at 1; leave it null for the latest version."];
          }
          break;
        case { Job: { } job }:
          if (job.StartAt is not null)
          {
            errors["Job.StartAt"] = ["A trigger starts its job when it fires; startAt is not allowed."];
          }
          else if (!SubmitJobHttpRequest.TryToCommand(job, out _, out var jobErrors))
          {
            foreach (var (field, messages) in jobErrors)
            {
              errors[$"Job.{field}"] = messages;
            }
          }
          break;
        case { Run: { } run }:
          if ((run.Tasks ?? []).Any(task => task?.StartAt is not null))
          {
            errors["Run.Tasks"] = ["A trigger starts its run when it fires; startAt is not allowed in its tasks."];
          }
          else if (!SubmitRunHttpRequest.TryToCommand(run, out _, out var runErrors))
          {
            foreach (var (field, messages) in runErrors)
            {
              errors[$"Run.{field}"] = messages;
            }
          }
          break;
      }
    }

    if (errors.Count > 0 || schedule is null)
    {
      schedule = null;
      return false;
    }
    errors = null;
    return true;
  }
}

public sealed record TriggerHttpResponse(
  Guid Id,
  string? Name,
  string Cron,
  string TimeZone,
  string Overlap,
  bool Paused,
  string Kind,
  SubmitJobHttpRequest? Job,
  SubmitRunHttpRequest? Run,
  TemplateTriggerHttpRequest? Template,
  DateTimeOffset? NextFireAt,
  IReadOnlyList<DateTimeOffset> NextFires,
  Guid? LastJobId,
  Guid? LastRunId,
  DateTimeOffset CreatedAt,
  DateTimeOffset UpdatedAt)
{
  internal static TriggerHttpResponse From(Trigger trigger, DateTimeOffset now)
  {
    IReadOnlyList<DateTimeOffset> upcoming = [];
    if (!trigger.Paused && TriggerSchedule.TryParse(trigger.Cron, trigger.TimeZone, out var schedule, out _, out _))
    {
      var after = trigger.NextFireAt is { } next && next > now ? next.AddTicks(-1) : now;
      upcoming = schedule.Upcoming(after, TriggerLimits.UpcomingFires);
    }
    return new TriggerHttpResponse(
      trigger.Id,
      trigger.Name,
      trigger.Cron,
      trigger.TimeZone,
      trigger.Overlap,
      trigger.Paused,
      trigger.Kind,
      trigger.Kind == TriggerKind.Job ? TriggerBodies.Read<SubmitJobHttpRequest>(trigger.Body) : null,
      trigger.Kind == TriggerKind.Run ? TriggerBodies.Read<SubmitRunHttpRequest>(trigger.Body) : null,
      trigger.Kind == TriggerKind.Template ? TriggerBodies.Read<TemplateTriggerHttpRequest>(trigger.Body) : null,
      trigger.NextFireAt,
      upcoming,
      trigger.LastJobId,
      trigger.LastRunId,
      trigger.CreatedAt,
      trigger.UpdatedAt);
  }
}

public sealed record TriggerFireHttpResponse(
  Guid Id,
  DateTimeOffset ScheduledAt,
  DateTimeOffset FiredAt,
  string Outcome,
  Guid? JobId,
  Guid? RunId,
  int Missed,
  string? Error)
{
  internal static TriggerFireHttpResponse From(TriggerFire fire) =>
    new(fire.Id, fire.ScheduledAt, fire.FiredAt, fire.Outcome, fire.JobId, fire.RunId, fire.Missed, fire.Error);
}

public sealed record TemplateTriggerHttpRequest(
  Guid TemplateId,
  int? Version = null,
  Dictionary<string, string>? Params = null,
  string? Priority = null);

public sealed record TriggerPreviewHttpRequest(string Cron, string? TimeZone = null);

public sealed record TriggerPreviewHttpResponse(IReadOnlyList<DateTimeOffset> NextFires);

public sealed record TriggerFirePageHttpResponse(IReadOnlyList<TriggerFireHttpResponse> Items, Guid? NextAfter);
