using Microsoft.EntityFrameworkCore;

using Npgsql;

using TaskFlow.Contracts.Runs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Persistence;

[Collection(InfraCollectionDefinition.Name)]
public sealed class DagSchemaTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private async Task<TaskFlowDbContext> MigratedContextAsync()
  {
    var builder = new DbContextOptionsBuilder<TaskFlowDbContext>();
    TaskFlowDbContext.ConfigureOptions(builder, await infra.CreateDatabaseAsync(Ct));
    var db = new TaskFlowDbContext(builder.Options);
    await db.Database.MigrateAsync(Ct);
    return db;
  }

  private static RunState NewRun(params string[] keys)
  {
    var now = TimeProvider.System.GetUtcNow();
    var run = new RunState { CorrelationId = Guid.CreateVersion7(), CurrentState = "running", CreatedAt = now, UpdatedAt = now };
    foreach (var key in keys)
    {
      var jobId = Guid.CreateVersion7();
      run.Tasks.Add(new RunTask { RunId = run.CorrelationId, JobId = jobId, TaskKey = key, TriggerRule = TriggerRule.AllSuccess });
    }
    return run;
  }

  private static IEnumerable<JobState> Jobs(RunState run) =>
    run.Tasks.Select(task => new JobState
    {
      CorrelationId = task.JobId,
      CurrentState = "blocked",
      Command = $"echo {task.TaskKey}",
      TimeoutSeconds = 60,
      StartAt = run.CreatedAt,
      CreatedAt = run.CreatedAt,
      UpdatedAt = run.CreatedAt,
      RunId = run.CorrelationId,
      TaskKey = task.TaskKey,
      TriggerRule = task.TriggerRule,
    });

  private static JobEdge Edge(RunState run, string parent, string child) => new()
  {
    RunId = run.CorrelationId,
    ParentId = run.Tasks.Single(t => t.TaskKey == parent).JobId,
    ChildId = run.Tasks.Single(t => t.TaskKey == child).JobId,
  };

  [Fact]
  public async Task Run_with_tasks_and_edges_is_loaded_together_with_its_row()
  {
    await using var db = await MigratedContextAsync();
    var run = NewRun("fetch", "build", "lint");
    run.Edges.Add(Edge(run, "fetch", "build"));
    run.Edges.Add(Edge(run, "fetch", "lint"));
    db.Add(run);
    db.AddRange(Jobs(run));
    await db.SaveChangesAsync(Ct);
    db.ChangeTracker.Clear();

    var loaded = await db.Set<RunState>().Include(r => r.Tasks).Include(r => r.Edges)
      .SingleAsync(r => r.CorrelationId == run.CorrelationId, Ct);

    Assert.Equal(["build", "fetch", "lint"], loaded.Tasks.Select(t => t.TaskKey).Order());
    Assert.Equal(2, loaded.Edges.Count);
    Assert.All(loaded.Tasks, t => Assert.False(t.Released));
    var tasks = await db.Jobs.Where(j => j.RunId == run.CorrelationId).OrderBy(j => j.TaskKey).ToListAsync(Ct);
    Assert.Equal(["build", "fetch", "lint"], tasks.Select(j => j.TaskKey));
    Assert.All(tasks, j => Assert.Equal(TriggerRule.AllSuccess, j.TriggerRule));
  }

  [Fact]
  public async Task Task_key_is_unique_within_a_run()
  {
    await using var db = await MigratedContextAsync();
    var run = NewRun("build");
    db.Add(run);
    db.AddRange(Jobs(run));
    await db.SaveChangesAsync(Ct);

    var duplicate = Jobs(run).Single();
    duplicate.CorrelationId = Guid.CreateVersion7();
    db.Add(duplicate);

    var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
  }

  [Fact]
  public async Task Edge_from_a_task_to_itself_is_rejected()
  {
    await using var db = await MigratedContextAsync();
    var run = NewRun("build");
    run.Edges.Add(Edge(run, "build", "build"));
    db.Add(run);
    db.AddRange(Jobs(run));

    var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
  }

  [Fact]
  public async Task Standalone_jobs_have_no_run_and_no_task_key()
  {
    await using var db = await MigratedContextAsync();
    var now = TimeProvider.System.GetUtcNow();
    foreach (var _ in Enumerable.Range(0, 2))
    {
      db.Jobs.Add(new JobState
      {
        CorrelationId = Guid.CreateVersion7(),
        CurrentState = "scheduled",
        Command = "echo hi",
        TimeoutSeconds = 60,
        StartAt = now,
        CreatedAt = now,
        UpdatedAt = now,
      });
    }

    await db.SaveChangesAsync(Ct);

    Assert.Equal(2, await db.Jobs.CountAsync(j => j.RunId == null && j.TaskKey == null && j.TriggerRule == null, Ct));
  }
}
