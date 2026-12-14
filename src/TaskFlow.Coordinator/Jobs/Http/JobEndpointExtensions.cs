using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class JobEndpointRouteBuilderExtensions
{
  public static IEndpointRouteBuilder MapJobEndpoints(
      this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints
        .MapGroup("/api/jobs")
        .WithTags("Jobs");

    group.MapPost("", SubmitAsync)
        .WithName("SubmitJob");

    group.MapGet("/{jobId:guid}", GetByIdAsync)
        .WithName("GetJob");

    return endpoints;
  }

  private static async Task<IResult> SubmitAsync(
    [FromHeader(Name = "Idempotency-Key")] string? idempotencyId,
    SubmitJobHttpRequest request,
    JobService jobService,
    CancellationToken cancellationToken)
  {
    // TODO(step 6): TypedResults, Idempotent-Replayed header, ProblemDetails for 400/422, 503.
    IdempotencyKey? idempotencyKey = null;
    if (idempotencyId is not null)
    {
      if (!IdempotencyKey.TryParse(idempotencyId, out var parsedKey, out var idempotencyError))
      {
        return Results.BadRequest(idempotencyError);
      }
      idempotencyKey = parsedKey;
    }

    if (!SubmitJobHttpRequest.TryParse(request, out var command, out var errors))
    {
      return Results.ValidationProblem(errors);
    }

    var requestHash = RequestFingerprint.Compute(request);
    var result = await jobService.SubmitAsync(idempotencyKey, requestHash, command, cancellationToken);

    return result switch
    {
      SubmitJobResult.Created created => Results.Created(
          $"/api/jobs/{created.Job.CorrelationId}",
          JobHttpResponse.FromDomain(created.Job)),
      SubmitJobResult.Replayed replayed => Results.Ok(JobHttpResponse.FromDomain(replayed.Job)),
      SubmitJobResult.FingerprintMismatch => Results.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "Idempotency-Key was already used for a different request."),
      _ => throw new InvalidOperationException($"Unexpected result: {result}"),
    };
  }

  private static async Task<IResult> GetByIdAsync(
      Guid jobId,
      TaskFlowDbContext dbContext,
      CancellationToken cancellationToken)
  {
    var job = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .FirstOrDefaultAsync(cancellationToken);

    return job is null
        ? Results.NotFound()
        : Results.Ok(JobHttpResponse.FromDomain(job));
  }
}
