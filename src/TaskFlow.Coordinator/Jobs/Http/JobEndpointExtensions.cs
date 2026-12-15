using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class JobEndpointRouteBuilderExtensions
{
  private const string GetJobRouteName = "GetJob";

  public static IEndpointRouteBuilder MapJobEndpoints(
      this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints
        .MapGroup("/api/jobs")
        .WithTags("Jobs");

    group.MapPost("", SubmitAsync)
        .WithName("SubmitJob");

    group.MapGet("/{jobId:guid}", GetByIdAsync)
        .WithName(GetJobRouteName);

    return endpoints;
  }

  private static async Task<Results<CreatedAtRoute<JobHttpResponse>, Ok<JobHttpResponse>, ValidationProblem, ProblemHttpResult>> SubmitAsync(
    [FromHeader(Name = IdempotencyHeaders.Key)] string? rawIdempotencyKey,
    SubmitJobHttpRequest request,
    JobService jobService,
    HttpContext httpContext,
    CancellationToken cancellationToken)
  {
    IdempotencyKey? idempotencyKey = null;
    if (rawIdempotencyKey is not null)
    {
      if (httpContext.Request.Headers[IdempotencyHeaders.Key].Count > 1)
      {
        return IdempotencyKeyProblem("Idempotency-Key must be sent exactly once.");
      }
      if (!IdempotencyKey.TryParse(rawIdempotencyKey, out var parsedKey, out var keyError))
      {
        return IdempotencyKeyProblem(keyError);
      }
      idempotencyKey = parsedKey;
    }

    if (!SubmitJobHttpRequest.TryToCommand(request, out var command, out var errors))
    {
      return TypedResults.ValidationProblem(errors);
    }

    var requestHash = RequestFingerprint.Compute(request);
    var result = await jobService.SubmitAsync(idempotencyKey, requestHash, command, cancellationToken);

    switch (result)
    {
      case SubmitJobResult.Created created:
        return TypedResults.CreatedAtRoute(
          JobHttpResponse.FromDomain(created.Job),
          GetJobRouteName,
          new { jobId = created.Job.CorrelationId });

      case SubmitJobResult.Replayed replayed:
        httpContext.Response.Headers[IdempotencyHeaders.Replayed] = "true";
        return TypedResults.Ok(JobHttpResponse.FromDomain(replayed.Job));

      case SubmitJobResult.FingerprintMismatch:
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "Idempotency-Key was already used for a different request.",
          detail: "Retry with the original request body, or use a new Idempotency-Key.");

      default:
        throw new InvalidOperationException($"Unexpected submit result: {result}");
    }
  }

  private static ValidationProblem IdempotencyKeyProblem(string error) =>
    TypedResults.ValidationProblem(new Dictionary<string, string[]>
    {
      [IdempotencyHeaders.Key] = [error],
    });

  private static async Task<Results<Ok<JobHttpResponse>, NotFound>> GetByIdAsync(
      Guid jobId,
      TaskFlowDbContext dbContext,
      CancellationToken cancellationToken)
  {
    var response = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(JobHttpResponse.Projection)
      .FirstOrDefaultAsync(cancellationToken);

    return response is null
        ? TypedResults.NotFound()
        : TypedResults.Ok(response);
  }
}
