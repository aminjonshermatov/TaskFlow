using System.Diagnostics;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using Npgsql;

using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Templates.Http;

public static class TemplateEndpointRouteBuilderExtensions
{
  private const string GetTemplateRouteName = "GetTemplate";
  private const string GetTemplateVersionRouteName = "GetTemplateVersion";
  private const int DefaultPageSize = 50;
  private const int MaxPageSize = 200;

  public static IEndpointRouteBuilder MapTemplateEndpoints(this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints
      .MapGroup("/api/templates")
      .WithTags("Templates")
      .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    group.MapGet("", ListAsync).WithName("ListTemplates");
    group.MapPost("", CreateAsync)
      .WithName("CreateTemplate")
      .ProducesProblem(StatusCodes.Status409Conflict)
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    group.MapGet("/{templateId:guid}", GetAsync).WithName(GetTemplateRouteName);
    group.MapPatch("/{templateId:guid}", PatchAsync)
      .WithName("PatchTemplate")
      .ProducesProblem(StatusCodes.Status409Conflict);
    group.MapDelete("/{templateId:guid}", ArchiveAsync)
      .WithName("ArchiveTemplate")
      .ProducesProblem(StatusCodes.Status409Conflict);
    group.MapPost("/{templateId:guid}/restore", RestoreAsync)
      .WithName("RestoreTemplate")
      .ProducesProblem(StatusCodes.Status409Conflict)
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    group.MapGet("/{templateId:guid}/versions", ListVersionsAsync).WithName("ListTemplateVersions");
    group.MapGet("/{templateId:guid}/versions/{version:int}", GetVersionAsync).WithName(GetTemplateVersionRouteName);
    group.MapPost("/{templateId:guid}/versions", CreateVersionAsync)
      .WithName("CreateTemplateVersion")
      .ProducesProblem(StatusCodes.Status409Conflict)
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    group.MapPost("/{templateId:guid}/runs", RunAsync)
      .WithName("RunTemplate")
      .ProducesProblem(StatusCodes.Status404NotFound)
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    return endpoints;
  }

  private static async Task<Results<Ok<TemplatePageHttpResponse>, ValidationProblem>> ListAsync(
    string? q,
    bool? archived,
    int? limit,
    Guid? after,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var pageSize = limit ?? DefaultPageSize;
    if (pageSize is < 1 or > MaxPageSize)
    {
      return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["limit"] = [$"Limit must be between 1 and {MaxPageSize}."] });
    }

    var query = archived == true
      ? dbContext.Templates.AsNoTracking().Where(template => template.ArchivedAt != null)
      : dbContext.Templates.AsNoTracking().Where(template => template.ArchivedAt == null);
    if (!string.IsNullOrWhiteSpace(q))
    {
      var needle = $"%{EscapeLike(q.Trim().ToLowerInvariant())}%";
      query = query.Where(template => EF.Functions.Like(template.NormalizedName, needle, "\\"));
    }
    if (after is { } cursor)
    {
      query = query.Where(template => template.Id.CompareTo(cursor) < 0);
    }

    var rows = await query
      .OrderByDescending(template => template.Id)
      .Take(pageSize + 1)
      .Select(template => new
      {
        Template = template,
        TaskCount = dbContext.TemplateVersions
          .Where(version => version.TemplateId == template.Id && version.Version == template.LatestVersion)
          .Select(version => version.TaskCount)
          .FirstOrDefault(),
      })
      .ToListAsync(ct);

    var nextAfter = rows.Count > pageSize ? rows[pageSize - 1].Template.Id : (Guid?)null;
    var items = rows
      .Take(pageSize)
      .Select(row => new TemplateSummaryHttpResponse(
        row.Template.Id, row.Template.Name, row.Template.Description, row.Template.LatestVersion, row.TaskCount, row.Template.UpdatedAt,
        row.Template.ArchivedAt))
      .ToList();
    return TypedResults.Ok(new TemplatePageHttpResponse(items, nextAfter));
  }

  private static async Task<Results<CreatedAtRoute<TemplateHttpResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
    CreateTemplateHttpRequest request,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    TemplateValidation.ValidateName(request.Name, errors);
    TemplateValidation.ValidateDescription(request.Description, errors);
    if (!TemplateValidation.TryValidateVersion(request.Definition, request.Params, request.Layout, request.Note, errors, out var validated))
    {
      return TypedResults.ValidationProblem(errors);
    }
    if (await RunService.CheckInputsAsync(dbContext, validated.Command, ct) is { } inputsProblem)
    {
      return InputsProblem(inputsProblem);
    }
    if (await dbContext.Templates.CountAsync(template => template.ArchivedAt == null, ct) >= TemplateLimits.MaxTemplates)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        title: "Too many templates.",
        detail: $"At most {TemplateLimits.MaxTemplates} templates are allowed; delete one first.");
    }

    var now = timeProvider.GetUtcNow();
    var template = new Template
    {
      Id = Guid.CreateVersion7(now),
      Name = request.Name.Trim(),
      NormalizedName = Normalize(request.Name),
      Description = request.Description,
      LatestVersion = 1,
      CreatedAt = now,
      UpdatedAt = now,
    };
    var version = NewVersion(template.Id, 1, validated, request.Note, now);
    dbContext.Templates.Add(template);
    dbContext.TemplateVersions.Add(version);
    try
    {
      await dbContext.SaveChangesAsync(ct);
    }
    catch (DbUpdateException exception) when (IsUniqueViolation(exception))
    {
      return NameTaken(template.Name);
    }
    return TypedResults.CreatedAtRoute(TemplateHttpResponse.From(template, version), GetTemplateRouteName, new { templateId = template.Id });
  }

  private static async Task<Results<Ok<TemplateHttpResponse>, NotFound>> GetAsync(
    Guid templateId,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var template = await dbContext.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.Id == templateId, ct);
    if (template is null)
    {
      return TypedResults.NotFound();
    }
    var version = await dbContext.TemplateVersions.AsNoTracking()
      .SingleAsync(v => v.TemplateId == templateId && v.Version == template.LatestVersion, ct);
    return TypedResults.Ok(TemplateHttpResponse.From(template, version));
  }

  private static async Task<Results<Ok<TemplateHttpResponse>, ValidationProblem, NotFound, ProblemHttpResult>> PatchAsync(
    Guid templateId,
    PatchTemplateHttpRequest request,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    if (request.Name is not null)
    {
      TemplateValidation.ValidateName(request.Name, errors);
    }
    if (request.Description is { Length: > 0 })
    {
      TemplateValidation.ValidateDescription(request.Description, errors);
    }
    if (errors.Count > 0)
    {
      return TypedResults.ValidationProblem(errors);
    }

    var template = await dbContext.Templates.SingleOrDefaultAsync(t => t.Id == templateId, ct);
    if (template is null)
    {
      return TypedResults.NotFound();
    }
    if (request.Name is { } name)
    {
      template.Name = name.Trim();
      template.NormalizedName = Normalize(name);
    }
    if (request.Description is not null)
    {
      template.Description = request.Description.Length == 0 ? null : request.Description;
    }
    template.UpdatedAt = timeProvider.GetUtcNow();
    try
    {
      await dbContext.SaveChangesAsync(ct);
    }
    catch (DbUpdateException exception) when (IsUniqueViolation(exception))
    {
      return NameTaken(template.Name);
    }
    var version = await dbContext.TemplateVersions.AsNoTracking()
      .SingleAsync(v => v.TemplateId == templateId && v.Version == template.LatestVersion, ct);
    return TypedResults.Ok(TemplateHttpResponse.From(template, version));
  }

  private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> ArchiveAsync(
    Guid templateId,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var template = await dbContext.Templates.SingleOrDefaultAsync(t => t.Id == templateId, ct);
    if (template is null)
    {
      return TypedResults.NotFound();
    }
    if (template.ArchivedAt is not null)
    {
      return TypedResults.NoContent();
    }
    var triggers = await dbContext.Triggers.AsNoTracking()
      .Where(trigger => trigger.TemplateId == templateId)
      .Select(trigger => trigger.Name ?? trigger.Id.ToString())
      .ToListAsync(ct);
    if (triggers.Count > 0)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The template is used by triggers.",
        detail: $"Delete or change these triggers first: {string.Join(", ", triggers)}.");
    }
    var now = timeProvider.GetUtcNow();
    template.ArchivedAt = now;
    template.UpdatedAt = now;
    await dbContext.SaveChangesAsync(ct);
    return TypedResults.NoContent();
  }

  private static async Task<Results<Ok<TemplateHttpResponse>, NotFound, ProblemHttpResult>> RestoreAsync(
    Guid templateId,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var template = await dbContext.Templates.SingleOrDefaultAsync(t => t.Id == templateId, ct);
    if (template is null)
    {
      return TypedResults.NotFound();
    }
    if (template.ArchivedAt is not null)
    {
      if (await dbContext.Templates.CountAsync(other => other.ArchivedAt == null, ct) >= TemplateLimits.MaxTemplates)
      {
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "Too many templates.",
          detail: $"At most {TemplateLimits.MaxTemplates} templates are allowed; archive one first.");
      }
      template.ArchivedAt = null;
      template.UpdatedAt = timeProvider.GetUtcNow();
      try
      {
        await dbContext.SaveChangesAsync(ct);
      }
      catch (DbUpdateException exception) when (IsUniqueViolation(exception))
      {
        return NameTaken(template.Name);
      }
    }
    var version = await dbContext.TemplateVersions.AsNoTracking()
      .SingleAsync(v => v.TemplateId == templateId && v.Version == template.LatestVersion, ct);
    return TypedResults.Ok(TemplateHttpResponse.From(template, version));
  }

  private static async Task<Results<Ok<TemplateVersionSummaryHttpResponse[]>, NotFound>> ListVersionsAsync(
    Guid templateId,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    if (!await dbContext.Templates.AnyAsync(t => t.Id == templateId, ct))
    {
      return TypedResults.NotFound();
    }
    var versions = await dbContext.TemplateVersions.AsNoTracking()
      .Where(version => version.TemplateId == templateId)
      .OrderByDescending(version => version.Version)
      .Select(version => new TemplateVersionSummaryHttpResponse(version.Version, version.CreatedAt, version.Note, version.TaskCount))
      .ToArrayAsync(ct);
    return TypedResults.Ok(versions);
  }

  private static async Task<Results<Ok<TemplateVersionHttpResponse>, NotFound>> GetVersionAsync(
    Guid templateId,
    int version,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var stored = await dbContext.TemplateVersions.AsNoTracking()
      .SingleOrDefaultAsync(v => v.TemplateId == templateId && v.Version == version, ct);
    return stored is null ? TypedResults.NotFound() : TypedResults.Ok(TemplateVersionHttpResponse.From(stored));
  }

  private static async Task<Results<CreatedAtRoute<TemplateVersionHttpResponse>, ValidationProblem, NotFound, ProblemHttpResult>> CreateVersionAsync(
    Guid templateId,
    CreateTemplateVersionHttpRequest request,
    TaskFlowDbContext dbContext,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    if (!TemplateValidation.TryValidateVersion(request.Definition, request.Params, request.Layout, request.Note, errors, out var validated))
    {
      return TypedResults.ValidationProblem(errors);
    }
    if (await RunService.CheckInputsAsync(dbContext, validated.Command, ct) is { } inputsProblem)
    {
      return InputsProblem(inputsProblem);
    }

    var strategy = dbContext.Database.CreateExecutionStrategy();
    return await strategy.ExecuteAsync<Results<CreatedAtRoute<TemplateVersionHttpResponse>, ValidationProblem, NotFound, ProblemHttpResult>>(
      async token =>
      {
        dbContext.ChangeTracker.Clear();
        await using var tx = await dbContext.Database.BeginTransactionAsync(token);
        var locked = await dbContext.Templates
          .FromSql($"select * from templates where id = {templateId} for update")
          .ToListAsync(token);
        if (locked is not [var template])
        {
          return TypedResults.NotFound();
        }
        if (template.ArchivedAt is not null)
        {
          return ArchivedProblem($"Template '{template.Name}' is archived; restore it to save a new version.");
        }
        if (request.BaseVersion != template.LatestVersion)
        {
          return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The template has a newer version.",
            detail: $"Version {template.LatestVersion} was saved after version {request.BaseVersion}; open it and apply the changes again.",
            extensions: new Dictionary<string, object?> { ["latestVersion"] = template.LatestVersion });
        }
        if (template.LatestVersion >= TemplateLimits.MaxVersions)
        {
          return TypedResults.Problem(
            statusCode: StatusCodes.Status422UnprocessableEntity,
            title: "Too many versions.",
            detail: $"A template keeps at most {TemplateLimits.MaxVersions} versions; create a new template.");
        }

        var now = timeProvider.GetUtcNow();
        var version = NewVersion(templateId, template.LatestVersion + 1, validated, request.Note, now);
        template.LatestVersion = version.Version;
        template.UpdatedAt = now;
        dbContext.TemplateVersions.Add(version);
        await dbContext.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        return TypedResults.CreatedAtRoute(
          TemplateVersionHttpResponse.From(version), GetTemplateVersionRouteName, new { templateId, version = version.Version });
      },
      ct);
  }

  private static async Task<Results<CreatedAtRoute<RunHttpResponse>, Ok<RunHttpResponse>, ValidationProblem, NotFound<ProblemDetails>, ProblemHttpResult>> RunAsync(
    Guid templateId,
    [FromHeader(Name = IdempotencyHeaders.Key)] string? rawIdempotencyKey,
    RunTemplateHttpRequest request,
    RunService runService,
    TemplateMetrics metrics,
    RunMetrics runMetrics,
    TaskFlowDbContext dbContext,
    HttpContext httpContext,
    CancellationToken ct)
  {
    if (!IdempotencyRequest.TryRead(rawIdempotencyKey, httpContext, out var idempotencyKey, out var keyProblem))
    {
      return keyProblem;
    }

    var plan = await TemplateRuns.PlanAsync(
      dbContext, templateId, request.Version, request.Params, request.Name, triggerId: null, errorPrefix: "", ct);
    switch (plan)
    {
      case TemplateRunPlan.NotFound notFound:
        return TypedResults.NotFound(new ProblemDetails
        {
          Status = StatusCodes.Status404NotFound,
          Title = "Template or version not found.",
          Detail = notFound.Reason,
        });
      case TemplateRunPlan.Invalid invalid:
        return TypedResults.ValidationProblem(invalid.Errors);
      case TemplateRunPlan.Archived archived:
        return ArchivedProblem(archived.Reason);
    }

    var ready = (TemplateRunPlan.Ready)plan;
    var result = await runService.SubmitAsync(idempotencyKey, ready.Fingerprint, ready.Command, ct, ready.Origin);
    switch (result)
    {
      case SubmitRunResult.Created created:
        RunReads.Tag(created.RunId);
        runMetrics.Submitted();
        metrics.RunCreated(TemplateMetrics.SourceApi);
        var body = created.Snapshot is { } snapshot
          ? RunReads.FromSnapshot(snapshot)
          : await RunReads.LoadAsync(dbContext, created.RunId, ct)
          ?? throw new UnreachableException($"Run {created.RunId} was just created.");
        return TypedResults.CreatedAtRoute(body, RunEndpointRouteBuilderExtensions.GetRunRouteName, new { runId = created.RunId });
      case SubmitRunResult.Replayed replayed:
        RunReads.Tag(replayed.RunId);
        httpContext.Response.Headers[IdempotencyHeaders.Replayed] = "true";
        return TypedResults.Ok(await RunReads.LoadAsync(dbContext, replayed.RunId, ct)
          ?? throw new UnreachableException($"Run {replayed.RunId} was found by its key."));
      case SubmitRunResult.InputsNotReady notReady:
        return InputsProblem(notReady.Reason);
      case SubmitRunResult.FingerprintMismatch:
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "Idempotency-Key was already used for a different request.",
          detail: "Retry with the original request body, or use a new Idempotency-Key.");
      default:
        throw new InvalidOperationException($"Unexpected submit result: {result}");
    }
  }

  private static TemplateVersion NewVersion(Guid templateId, int number, ValidatedTemplateVersion validated, string? note, DateTimeOffset now) =>
    new()
    {
      TemplateId = templateId,
      Version = number,
      Definition = validated.Definition,
      Params = validated.Params,
      Layout = validated.Layout,
      TaskCount = validated.TaskCount,
      Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
      CreatedAt = now,
    };

  private static ProblemHttpResult InputsProblem(string reason) =>
    TypedResults.Problem(
      statusCode: StatusCodes.Status422UnprocessableEntity,
      title: "An input resource cannot be used.",
      detail: reason);

  private static ProblemHttpResult ArchivedProblem(string reason) =>
    TypedResults.Problem(
      statusCode: StatusCodes.Status409Conflict,
      title: "The template is archived.",
      detail: reason);

  private static ProblemHttpResult NameTaken(string name) =>
    TypedResults.Problem(
      statusCode: StatusCodes.Status409Conflict,
      title: "A template with this name exists.",
      detail: $"Template names are unique regardless of case; '{name}' is taken.");

  private static bool IsUniqueViolation(DbUpdateException exception) =>
    exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };


  private static string Normalize(string name) => name.Trim().ToLowerInvariant();

  private static string EscapeLike(string value) =>
    value.Replace("\\", "\\\\", StringComparison.Ordinal)
      .Replace("%", "\\%", StringComparison.Ordinal)
      .Replace("_", "\\_", StringComparison.Ordinal);
}
