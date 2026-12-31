using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using TaskFlow.Coordinator.Templates;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Triggers.Http;

public static class TriggerEndpointRouteBuilderExtensions
{
  private const string GetTriggerRouteName = "GetTrigger";
  private const int DefaultFirePageSize = 50;
  private const int MaxFirePageSize = 200;

  public static IEndpointRouteBuilder MapTriggerEndpoints(this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints.MapGroup("/api/triggers").WithTags("Triggers");

    group.MapPost("", CreateAsync)
      .WithName("CreateTrigger")
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    group.MapGet("", ListAsync).WithName("ListTriggers");
    group.MapPost("/preview", Preview).WithName("PreviewTrigger");
    group.MapGet("/{triggerId:guid}", GetAsync).WithName(GetTriggerRouteName);
    group.MapPut("/{triggerId:guid}", ReplaceAsync).WithName("ReplaceTrigger");
    group.MapDelete("/{triggerId:guid}", DeleteAsync).WithName("DeleteTrigger");
    group.MapPost("/{triggerId:guid}/pause", (Guid triggerId, TaskFlowDbContext db, TimeProvider time, CancellationToken ct) =>
      SetPausedAsync(triggerId, paused: true, db, time, ct)).WithName("PauseTrigger");
    group.MapPost("/{triggerId:guid}/resume", (Guid triggerId, TaskFlowDbContext db, TimeProvider time, CancellationToken ct) =>
      SetPausedAsync(triggerId, paused: false, db, time, ct)).WithName("ResumeTrigger");
    group.MapGet("/{triggerId:guid}/fires", ListFiresAsync).WithName("ListTriggerFires");

    return endpoints;
  }

  private static async Task<Results<CreatedAtRoute<TriggerHttpResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
    TriggerHttpRequest request,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    if (!TriggerHttpRequest.TryValidate(request, out var schedule, out var errors))
    {
      return TypedResults.ValidationProblem(errors);
    }
    if (await TemplateErrorsAsync(request, dbContext, ct) is { } templateErrors)
    {
      return TypedResults.ValidationProblem(templateErrors);
    }
    if (await dbContext.Triggers.CountAsync(ct) >= TriggerLimits.MaxTriggers)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        title: "Too many triggers.",
        detail: $"At most {TriggerLimits.MaxTriggers} triggers are allowed; delete one first.");
    }

    var now = timeProvider.GetUtcNow();
    var trigger = new Trigger { Id = Guid.CreateVersion7(now), CreatedAt = now };
    Apply(trigger, request, schedule, now);
    if (!await SaveAsync(dbContext, request, () => dbContext.Triggers.Add(trigger), ct))
    {
      return TypedResults.ValidationProblem(ArchivedTemplateErrors());
    }
    return TypedResults.CreatedAtRoute(TriggerHttpResponse.From(trigger, now), GetTriggerRouteName, new { triggerId = trigger.Id });
  }

  private static Results<Ok<TriggerPreviewHttpResponse>, ValidationProblem> Preview(
    TriggerPreviewHttpRequest request,
    TimeProvider timeProvider)
  {
    var errors = new Dictionary<string, string[]>();
    if (!TriggerHttpRequest.TryParseSchedule(request.Cron, request.TimeZone, errors, out var schedule))
    {
      return TypedResults.ValidationProblem(errors);
    }
    return TypedResults.Ok(new TriggerPreviewHttpResponse(schedule.Upcoming(timeProvider.GetUtcNow(), TriggerLimits.UpcomingFires)));
  }

  private static async Task<Ok<TriggerHttpResponse[]>> ListAsync(
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var now = timeProvider.GetUtcNow();
    var triggers = await dbContext.Triggers.AsNoTracking().OrderByDescending(trigger => trigger.Id).ToListAsync(ct);
    return TypedResults.Ok(triggers.Select(trigger => TriggerHttpResponse.From(trigger, now)).ToArray());
  }

  private static async Task<Results<Ok<TriggerHttpResponse>, NotFound>> GetAsync(
    Guid triggerId,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var trigger = await dbContext.Triggers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == triggerId, ct);
    return trigger is null ? TypedResults.NotFound() : TypedResults.Ok(TriggerHttpResponse.From(trigger, timeProvider.GetUtcNow()));
  }

  private static async Task<Results<Ok<TriggerHttpResponse>, ValidationProblem, NotFound>> ReplaceAsync(
    Guid triggerId,
    TriggerHttpRequest request,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    if (!TriggerHttpRequest.TryValidate(request, out var schedule, out var errors))
    {
      return TypedResults.ValidationProblem(errors);
    }
    if (await TemplateErrorsAsync(request, dbContext, ct) is { } templateErrors)
    {
      return TypedResults.ValidationProblem(templateErrors);
    }
    var trigger = await dbContext.Triggers.SingleOrDefaultAsync(t => t.Id == triggerId, ct);
    if (trigger is null)
    {
      return TypedResults.NotFound();
    }

    var now = timeProvider.GetUtcNow();
    Apply(trigger, request, schedule, now);
    if (!await SaveAsync(dbContext, request, () => { }, ct))
    {
      return TypedResults.ValidationProblem(ArchivedTemplateErrors());
    }
    return TypedResults.Ok(TriggerHttpResponse.From(trigger, now));
  }

  private static async Task<Results<NoContent, NotFound>> DeleteAsync(
    Guid triggerId,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var deleted = await dbContext.Triggers.Where(t => t.Id == triggerId).ExecuteDeleteAsync(ct);
    return deleted == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
  }

  private static async Task<Results<Ok<TriggerHttpResponse>, NotFound>> SetPausedAsync(
    Guid triggerId,
    bool paused,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var trigger = await dbContext.Triggers.SingleOrDefaultAsync(t => t.Id == triggerId, ct);
    if (trigger is null)
    {
      return TypedResults.NotFound();
    }

    var now = timeProvider.GetUtcNow();
    if (trigger.Paused != paused)
    {
      trigger.Paused = paused;
      trigger.NextFireAt = paused || !TriggerSchedule.TryParse(trigger.Cron, trigger.TimeZone, out var schedule, out _, out _)
        ? null
        : schedule.NextAfter(now);
      trigger.UpdatedAt = now;
      await dbContext.SaveChangesAsync(ct);
    }
    return TypedResults.Ok(TriggerHttpResponse.From(trigger, now));
  }

  private static async Task<Results<Ok<TriggerFirePageHttpResponse>, ValidationProblem, NotFound>> ListFiresAsync(
    Guid triggerId,
    int? limit,
    Guid? after,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var pageSize = limit ?? DefaultFirePageSize;
    if (pageSize is < 1 or > MaxFirePageSize)
    {
      return TypedResults.ValidationProblem(new Dictionary<string, string[]>
      {
        ["limit"] = [$"Limit must be between 1 and {MaxFirePageSize}."],
      });
    }
    if (!await dbContext.Triggers.AnyAsync(t => t.Id == triggerId, ct))
    {
      return TypedResults.NotFound();
    }

    var query = dbContext.TriggerFires.AsNoTracking().Where(fire => fire.TriggerId == triggerId);
    if (after is { } cursor)
    {
      query = query.Where(fire => fire.Id.CompareTo(cursor) < 0);
    }
    var fires = await query.OrderByDescending(fire => fire.Id).Take(pageSize + 1).ToListAsync(ct);
    var nextAfter = fires.Count > pageSize ? fires[pageSize - 1].Id : (Guid?)null;
    if (nextAfter is not null)
    {
      fires.RemoveAt(pageSize);
    }
    return TypedResults.Ok(new TriggerFirePageHttpResponse([.. fires.Select(TriggerFireHttpResponse.From)], nextAfter));
  }

  private static async Task<bool> SaveAsync(
    TaskFlowDbContext dbContext,
    TriggerHttpRequest request,
    Action stage,
    CancellationToken ct)
  {
    if (request.Template is not { } template)
    {
      stage();
      await dbContext.SaveChangesAsync(ct);
      return true;
    }
    var strategy = dbContext.Database.CreateExecutionStrategy();
    return await strategy.ExecuteAsync(
      async token =>
      {
        await using var tx = await dbContext.Database.BeginTransactionAsync(token);
        var locked = await TemplateLocks.LockAsync(dbContext, template.TemplateId, token);
        if (locked is null || locked.ArchivedAt is not null)
        {
          return false;
        }
        stage();
        await dbContext.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        return true;
      },
      ct);
  }

  private static Dictionary<string, string[]> ArchivedTemplateErrors() =>
    new() { ["Template.TemplateId"] = ["The template was archived or removed meanwhile; choose another one."] };

  private static async Task<Dictionary<string, string[]>?> TemplateErrorsAsync(
    TriggerHttpRequest request,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    if (request.Template is not { } template)
    {
      return null;
    }
    var plan = await TemplateRuns.PlanAsync(
      dbContext, template.TemplateId, template.Version, template.Params, name: null, template.Priority, triggerId: null, errorPrefix: "Template.", ct);
    return plan switch
    {
      TemplateRunPlan.NotFound notFound => new Dictionary<string, string[]> { ["Template.TemplateId"] = [notFound.Reason] },
      TemplateRunPlan.Archived archived => new Dictionary<string, string[]> { ["Template.TemplateId"] = [archived.Reason] },
      TemplateRunPlan.Invalid invalid => invalid.Errors,
      _ => null,
    };
  }

  private static void Apply(Trigger trigger, TriggerHttpRequest request, TriggerSchedule schedule, DateTimeOffset now)
  {
    trigger.Name = request.Name;
    trigger.Cron = request.Cron.Trim();
    trigger.TimeZone = request.TimeZone ?? TriggerSchedule.DefaultTimeZone;
    trigger.Overlap = request.Overlap ?? TriggerOverlap.Skip;
    trigger.Paused = request.Paused ?? false;
    (trigger.Kind, trigger.Body, trigger.TemplateId) = request switch
    {
      { Job: { } job } => (TriggerKind.Job, TriggerBodies.Write(job), (Guid?)null),
      { Run: { } run } => (TriggerKind.Run, TriggerBodies.Write(run), null),
      _ => (TriggerKind.Template, TriggerBodies.Write(request.Template!), request.Template!.TemplateId),
    };
    trigger.NextFireAt = trigger.Paused ? null : schedule.NextAfter(now);
    trigger.UpdatedAt = now;
  }
}
