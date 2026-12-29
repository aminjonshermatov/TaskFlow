using System.Diagnostics;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Resources.Http;

public static partial class ResourceEndpointRouteBuilderExtensions
{
  private const string GetResourceRouteName = "GetResource";
  private const int DefaultPageSize = 50;
  private const int MaxPageSize = 200;

  public static IEndpointRouteBuilder MapResourceEndpoints(this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints
      .MapGroup("/api/resources")
      .WithTags("Resources")
      .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    group.MapPost("", CreateAsync)
      .WithName("CreateResource");

    group.MapGet("", ListAsync)
      .WithName("ListResources");

    group.MapGet("/{resourceId:guid}", GetAsync)
      .WithName(GetResourceRouteName)
      .ProducesProblem(StatusCodes.Status404NotFound);

    group.MapPost("/{resourceId:guid}/upload", RenewUploadAsync)
      .WithName("RenewResourceUpload")
      .ProducesProblem(StatusCodes.Status404NotFound)
      .ProducesProblem(StatusCodes.Status409Conflict);

    group.MapPost("/{resourceId:guid}/complete", CompleteAsync)
      .WithName("CompleteResourceUpload")
      .ProducesProblem(StatusCodes.Status404NotFound)
      .ProducesProblem(StatusCodes.Status409Conflict)
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    group.MapGet("/{resourceId:guid}/content", DownloadAsync)
      .WithName("DownloadResourceContent")
      .Produces(StatusCodes.Status302Found)
      .ProducesProblem(StatusCodes.Status404NotFound)
      .ProducesProblem(StatusCodes.Status409Conflict);

    group.MapDelete("/{resourceId:guid}", DeleteAsync)
      .WithName("DeleteResource")
      .ProducesProblem(StatusCodes.Status404NotFound)
      .ProducesProblem(StatusCodes.Status409Conflict);

    return endpoints;
  }

  private static async Task<Results<CreatedAtRoute<ResourceCreatedHttpResponse>, ValidationProblem>> CreateAsync(
    CreateResourceHttpRequest request,
    TaskFlowDbContext dbContext,
    IObjectStorage storage,
    IOptions<ResourceOptions> options,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    if (!CreateResourceHttpRequest.TryValidate(request, out var kind, out var errors))
    {
      return TypedResults.ValidationProblem(errors);
    }

    var now = timeProvider.GetUtcNow();
    var resource = new Resource
    {
      Id = Guid.CreateVersion7(now),
      Name = request.Name,
      Kind = kind,
      Status = ResourceStatus.Pending,
      Size = request.Size,
      Sha256 = request.Sha256,
      CreatedByKind = ResourceCreator.User,
      CreatedAt = now,
      ExpiresAt = now.AddDays(request.TtlDays ?? ResourceLimits.TtlDaysDefault),
    };
    dbContext.Resources.Add(resource);
    await dbContext.SaveChangesAsync(ct);
    TagResource(resource.Id);

    var upload = await UploadOfAsync(resource, storage, options.Value, now);
    return TypedResults.CreatedAtRoute(
      new ResourceCreatedHttpResponse(ResourceHttpResponse.From(resource), upload),
      GetResourceRouteName,
      new { resourceId = resource.Id });
  }

  private static async Task<Results<Ok<ResourcePageHttpResponse>, ValidationProblem>> ListAsync(
    string? createdBy,
    Guid? jobId,
    string? q,
    string? status,
    int? limit,
    Guid? after,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    if (createdBy is not null && !ResourceCreator.All.Contains(createdBy))
    {
      errors["createdBy"] = [$"Unknown creator '{createdBy}'. Allowed: {ResourceCreator.Job}, {ResourceCreator.User}."];
    }

    var search = string.IsNullOrEmpty(q) ? null : q;
    if (search is { Length: > ResourceLimits.NameMaxLength })
    {
      errors["q"] = [$"Search text must be at most {ResourceLimits.NameMaxLength} characters."];
    }
    if (status is not null && !ResourceStatus.All.Contains(status))
    {
      errors["status"] = [$"Unknown status '{status}'. Allowed: {string.Join(", ", ResourceStatus.All)}."];
    }

    var pageSize = limit ?? DefaultPageSize;
    if (pageSize is < 1 or > MaxPageSize)
    {
      errors["limit"] = [$"Limit must be between 1 and {MaxPageSize}."];
    }

    if (errors.Count > 0)
    {
      return TypedResults.ValidationProblem(errors);
    }

    var query = dbContext.Resources.AsNoTracking();
    if (createdBy is not null)
    {
      query = query.Where(resource => resource.CreatedByKind == createdBy);
    }
    if (jobId is { } job)
    {
      query = query.Where(resource => resource.CreatedByJobId == job);
    }
    if (search is not null)
    {
      var pattern = SqlLike.Contains(search);
      query = query.Where(resource => EF.Functions.ILike(resource.Name, pattern, SqlLike.EscapeCharacter));
    }
    if (status is not null)
    {
      query = query.Where(resource => resource.Status == status);
    }
    if (after is { } cursor)
    {
      query = query.Where(resource => resource.Id.CompareTo(cursor) < 0);
    }

    var resources = await query
      .OrderByDescending(resource => resource.Id)
      .Take(pageSize + 1)
      .ToListAsync(ct);

    var nextAfter = resources.Count > pageSize ? resources[pageSize - 1].Id : (Guid?)null;
    if (nextAfter is not null)
    {
      resources.RemoveAt(pageSize);
    }

    return TypedResults.Ok(new ResourcePageHttpResponse([.. resources.Select(ResourceHttpResponse.From)], nextAfter));
  }

  private static async Task<Results<Ok<ResourceHttpResponse>, NotFound>> GetAsync(
    Guid resourceId,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    TagResource(resourceId);
    var resource = await dbContext.Resources.AsNoTracking().SingleOrDefaultAsync(r => r.Id == resourceId, ct);
    return resource is null ? TypedResults.NotFound() : TypedResults.Ok(ResourceHttpResponse.From(resource));
  }

  private static async Task<Results<Ok<ResourceUploadHttpResponse>, NotFound, ProblemHttpResult>> RenewUploadAsync(
    Guid resourceId,
    TaskFlowDbContext dbContext,
    IObjectStorage storage,
    IOptions<ResourceOptions> options,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    TagResource(resourceId);
    var resource = await dbContext.Resources.AsNoTracking().SingleOrDefaultAsync(r => r.Id == resourceId, ct);
    if (resource is null)
    {
      return TypedResults.NotFound();
    }
    if (UploadRefusal(resource) is { } refusal)
    {
      return refusal;
    }
    return TypedResults.Ok(await UploadOfAsync(resource, storage, options.Value, timeProvider.GetUtcNow()));
  }

  private static async Task<Results<Ok<ResourceHttpResponse>, NotFound, ProblemHttpResult>> CompleteAsync(
    Guid resourceId,
    TaskFlowDbContext dbContext,
    IObjectStorage storage,
    ILoggerFactory loggerFactory,
    CancellationToken ct)
  {
    TagResource(resourceId);
    var resource = await dbContext.Resources.SingleOrDefaultAsync(r => r.Id == resourceId, ct);
    if (resource is null)
    {
      return TypedResults.NotFound();
    }
    if (resource is { Status: ResourceStatus.Ready, CreatedByKind: ResourceCreator.User })
    {
      return TypedResults.Ok(ResourceHttpResponse.From(resource));
    }
    if (UploadRefusal(resource) is { } refusal)
    {
      return refusal;
    }

    var key = ResourceObjects.KeyOf(resourceId);
    var stored = await storage.GetInfoAsync(key, ct);
    if (stored is null)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Resource content is not uploaded yet.",
        detail: $"Upload the content of resource {resourceId} with the URL from the upload instructions, then complete it.");
    }

    var expectedSha256 = Convert.ToBase64String(Convert.FromHexString(resource.Sha256!));
    if (stored.Size != resource.Size || stored.Sha256Base64 != expectedSha256)
    {
      resource.Status = ResourceStatus.Failed;
      await dbContext.SaveChangesAsync(ct);
      await DeleteObjectAsync(storage, key, loggerFactory, resourceId);
      return TypedResults.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        title: "Uploaded content does not match the resource.",
        detail: $"Expected {resource.Size} bytes with SHA-256 {resource.Sha256}; the storage has {stored.Size} bytes. The resource is failed; create a new one.");
    }

    resource.Status = ResourceStatus.Ready;
    await dbContext.SaveChangesAsync(ct);
    return TypedResults.Ok(ResourceHttpResponse.From(resource));
  }

  private static async Task<Results<RedirectHttpResult, NotFound, ProblemHttpResult>> DownloadAsync(
    Guid resourceId,
    TaskFlowDbContext dbContext,
    IObjectStorage storage,
    IOptions<ResourceOptions> options,
    CancellationToken ct)
  {
    TagResource(resourceId);
    var resource = await dbContext.Resources.AsNoTracking().SingleOrDefaultAsync(r => r.Id == resourceId, ct);
    if (resource is null)
    {
      return TypedResults.NotFound();
    }
    if (resource.Status != ResourceStatus.Ready)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Resource has no content.",
        detail: $"Resource {resourceId} is '{resource.Status}'.");
    }

    var name = resource.Kind == ResourceKindNames.Directory ? $"{resource.Name}.tar" : resource.Name;
    var url = await storage.PresignAsync(
      ResourceObjects.KeyOf(resourceId),
      StorageAccess.Read,
      options.Value.DownloadUrlLifetime,
      new PresignOptions(StorageAudience.Public, DownloadName: name));
    return TypedResults.Redirect(url.ToString());
  }

  private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteAsync(
    Guid resourceId,
    TaskFlowDbContext dbContext,
    IObjectStorage storage,
    ILoggerFactory loggerFactory,
    CancellationToken ct)
  {
    TagResource(resourceId);
    var neededBy = await dbContext.Set<JobInput>()
      .AsNoTracking()
      .Where(input => input.ResourceId == resourceId)
      .Join(dbContext.Jobs, input => input.JobId, job => job.CorrelationId, (_, job) => job)
      .Where(job => ResourceObjects.NotStartedJobStatuses.Contains(job.CurrentState))
      .Select(job => (Guid?)job.CorrelationId)
      .FirstOrDefaultAsync(ct);
    if (neededBy is { } jobId)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Resource is still needed.",
        detail: $"Resource {resourceId} is an input of job {jobId}, which has not started yet.");
    }

    var deleted = await dbContext.Resources.Where(r => r.Id == resourceId).ExecuteDeleteAsync(ct);
    if (deleted == 0)
    {
      return TypedResults.NotFound();
    }

    await DeleteObjectAsync(storage, ResourceObjects.KeyOf(resourceId), loggerFactory, resourceId);
    return TypedResults.NoContent();
  }

  private static ProblemHttpResult? UploadRefusal(Resource resource) =>
    resource switch
    {
      { CreatedByKind: ResourceCreator.Job } => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Resource content cannot be uploaded.",
        detail: "The content of a job output is uploaded by its worker."),
      { Status: not ResourceStatus.Pending } => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Resource content cannot be uploaded.",
        detail: $"The resource is '{resource.Status}'; a resource is immutable once it has content."),
      _ => null,
    };

  private static async Task<ResourceUploadHttpResponse> UploadOfAsync(
    Resource resource,
    IObjectStorage storage,
    ResourceOptions options,
    DateTimeOffset now)
  {
    var sha256 = Convert.ToBase64String(Convert.FromHexString(resource.Sha256!));
    var url = await storage.PresignAsync(
      ResourceObjects.KeyOf(resource.Id),
      StorageAccess.Write,
      options.UploadUrlLifetime,
      new PresignOptions(StorageAudience.Public, Sha256Base64: sha256));
    return new ResourceUploadHttpResponse(
      url,
      HttpMethods.Put,
      new Dictionary<string, string>(StringComparer.Ordinal) { [StorageHeaders.ChecksumSha256] = sha256 },
      now + options.UploadUrlLifetime);
  }

  private static async Task DeleteObjectAsync(IObjectStorage storage, string key, ILoggerFactory loggerFactory, Guid resourceId)
  {
    try
    {
      await storage.DeleteAsync(key, CancellationToken.None);
    }
    catch (Exception exception) when (exception is not OperationCanceledException)
    {
      LogObjectNotDeleted(loggerFactory.CreateLogger(typeof(ResourceEndpointRouteBuilderExtensions)), exception, resourceId);
    }
  }

  private static void TagResource(Guid resourceId) =>
    Activity.Current?.SetTag(OtelConstants.ResourceIdTag, resourceId);

  [LoggerMessage(1, LogLevel.Warning, "The object of resource {ResourceId} was not removed from the storage; it stays as an orphan.")]
  private static partial void LogObjectNotDeleted(ILogger logger, Exception exception, Guid resourceId);
}
