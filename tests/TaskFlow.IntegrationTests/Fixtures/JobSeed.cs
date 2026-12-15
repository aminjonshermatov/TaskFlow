using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Fixtures;

internal static class JobSeed
{
  public static async Task<List<Guid>> InsertAsync(
    IServiceProvider services, IEnumerable<string> states, CancellationToken ct)
  {
    var now = TimeProvider.System.GetUtcNow();
    var jobs = states.Select(state => new JobState
    {
      CorrelationId = Guid.CreateVersion7(),
      CurrentState = state,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      DueAt = null,
      CreatedAt = now,
      UpdatedAt = now,
    }).ToList();

    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.AddRange(jobs);
    await db.SaveChangesAsync(ct);

    return [.. jobs.Select(job => job.CorrelationId)];
  }
}
