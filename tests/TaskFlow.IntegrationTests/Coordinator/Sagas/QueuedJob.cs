using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

internal static class QueuedJob
{
  public static async Task SeedAsync(IServiceProvider services, Guid jobId, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(ct);

    var now = TimeProvider.System.GetUtcNow();
    db.Jobs.Add(new JobState
    {
      CorrelationId = jobId,
      CurrentState = JobStatus.Queued,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      CurrentAttempt = 1,
      CreatedAt = now,
      UpdatedAt = now,
      Attempts = [new JobAttempt { JobId = jobId, Attempt = 1 }],
    });
    await db.SaveChangesAsync(ct);
  }
}
