using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Terminals;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Terminals.Http;

internal static class TerminalEndpoint
{
  private const int DefaultColumns = 80;
  private const int DefaultRows = 24;

  public static IEndpointRouteBuilder MapTerminalEndpoint(this IEndpointRouteBuilder endpoints)
  {
    endpoints.MapGet("/api/jobs/{jobId:guid}/terminal", HandleAsync)
      .WithName("OpenJobTerminal")
      .ExcludeFromDescription();
    return endpoints;
  }

  private static async Task<Results<EmptyHttpResult, NotFound, ProblemHttpResult>> HandleAsync(
    Guid jobId,
    int? columns,
    int? rows,
    TaskFlowDbContext dbContext,
    TerminalGateway gateway,
    IOptions<TerminalOptions> options,
    TimeProvider timeProvider,
    HttpContext httpContext,
    CancellationToken ct)
  {
    if (!options.Value.Enabled)
    {
      return TypedResults.NotFound();
    }

    if (!options.Value.IsAllowed(httpContext.Request.Headers.Origin))
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Origin is not allowed.",
        detail: "The terminal opens only from the origins listed in Terminal:AllowedOrigins.");
    }

    var (width, height) = (columns ?? DefaultColumns, rows ?? DefaultRows);
    if (!httpContext.WebSockets.IsWebSocketRequest || !TerminalLimits.IsSize(width) || !TerminalLimits.IsSize(height))
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Not a terminal request.",
        detail: $"Open a WebSocket; columns and rows must be between {TerminalLimits.MinSize} and {TerminalLimits.MaxSize}.");
    }

    var job = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => new
      {
        job.CurrentState,
        job.CurrentAttempt,
        Current = job.Attempts.FirstOrDefault(attempt => attempt.Attempt == job.CurrentAttempt),
      })
      .SingleOrDefaultAsync(ct);
    if (job is null)
    {
      return TypedResults.NotFound();
    }

    if (job.CurrentState != JobStatus.Running && job.Current?.IsSandboxHeld(timeProvider.GetUtcNow()) is not true)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Job is not running.",
        detail: $"Job {jobId} is '{job.CurrentState}'; a terminal opens next to a running command or in a held sandbox.");
    }

    using var socket = await httpContext.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
    {
      KeepAliveInterval = options.Value.KeepAliveInterval,
      KeepAliveTimeout = options.Value.SilenceTimeout,
    });
    await gateway.RunAsync(socket, jobId, job.CurrentAttempt, width, height, ct);
    return TypedResults.Empty;
  }
}
