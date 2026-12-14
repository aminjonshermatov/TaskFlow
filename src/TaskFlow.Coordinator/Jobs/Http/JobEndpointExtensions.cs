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
      SubmitJobHttpRequest request,
      JobService jobService,
      CancellationToken cancellationToken)
  {
    if (SubmitJobHttpRequest.TryParse(request, out var command, out var error))
    {
      var job = await jobService.SubmitAsync(command, cancellationToken);
      return Results.Created(
        $"/api/jobs/{job.CorrelationId}",
        JobHttpResponse.FromDomain(job));
    }
    return Results.ValidationProblem(error);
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
