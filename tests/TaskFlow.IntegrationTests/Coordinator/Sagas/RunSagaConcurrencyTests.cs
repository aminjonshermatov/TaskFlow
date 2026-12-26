using System.Collections.Concurrent;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Options;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunSagaConcurrencyTests(InfraFixture infra)
{
  private const int Runs = 20;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private sealed record DiamondRun(Guid RunId, Guid Left, Guid Right, Guid Child);

  private static async Task<DiamondRun> SeedAsync(IServiceProvider services)
  {
    var now = TimeProvider.System.GetUtcNow();
    var run = new DiamondRun(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

    var state = new RunState { CorrelationId = run.RunId, CurrentState = "running", CreatedAt = now, UpdatedAt = now };
    foreach (var (jobId, key, status) in new[] { (run.Left, "left", JobStatus.Running), (run.Right, "right", JobStatus.Running), (run.Child, "child", JobStatus.Blocked) })
    {
      db.Jobs.Add(new JobState
      {
        CorrelationId = jobId,
        CurrentState = status,
        Command = $"echo {key}",
        TimeoutSeconds = 60,
        StartAt = now,
        CreatedAt = now,
        UpdatedAt = now,
        RunId = run.RunId,
        TaskKey = key,
        TriggerRule = TriggerRule.AllSuccess,
      });
      state.Tasks.Add(new RunTask { RunId = run.RunId, JobId = jobId, TaskKey = key, TriggerRule = TriggerRule.AllSuccess });
    }
    state.Edges.Add(new JobEdge { RunId = run.RunId, ParentId = run.Left, ChildId = run.Child });
    state.Edges.Add(new JobEdge { RunId = run.RunId, ParentId = run.Right, ChildId = run.Child });
    db.Add(state);
    await db.SaveChangesAsync(Ct);
    return run;
  }

  [Fact]
  public async Task Two_parents_finishing_at_once_on_two_coordinators_unblock_the_child_exactly_once()
  {
    var unblocks = new UnblockCounter();
    using var first = await infra.BuildHostAsync(ct: Ct);
    var connectionString = first.Services.GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString;
    using var second = await infra.BuildHostAsync(
      new Dictionary<string, string?> { ["Postgres:ConnectionString"] = connectionString }, null, Ct);
    await using (var scope = first.Services.CreateAsyncScope())
    {
      await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(Ct);
    }
    var runs = new List<DiamondRun>();
    for (var i = 0; i < Runs; i++)
    {
      runs.Add(await SeedAsync(first.Services));
    }
    var firstCompleted = new CompletedCounter();
    var secondCompleted = new CompletedCounter();
    first.Services.GetRequiredService<IBus>().ConnectConsumeObserver(unblocks);
    second.Services.GetRequiredService<IBus>().ConnectConsumeObserver(unblocks);
    first.Services.GetRequiredService<IBus>().ConnectConsumeObserver(firstCompleted);
    second.Services.GetRequiredService<IBus>().ConnectConsumeObserver(secondCompleted);

    await Task.WhenAll(first.StartAsync(Ct), second.StartAsync(Ct));
    try
    {
      var left = first.Services.GetRequiredService<IBus>();
      var right = second.Services.GetRequiredService<IBus>();
      await Task.WhenAll(runs.SelectMany(run => new[]
      {
        left.Publish(new JobCompleted(run.RunId, run.Left, JobStatus.Succeeded), Ct),
        right.Publish(new JobCompleted(run.RunId, run.Right, JobStatus.Succeeded), Ct),
      }));

      var children = runs.Select(run => run.Child).ToList();
      await WaitAsync(first.Services, db => db.Jobs.CountAsync(j => children.Contains(j.CorrelationId) && j.CurrentState == JobStatus.Scheduled, Ct), Runs);

      await using var check = first.Services.CreateAsyncScope();
      var db = check.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
      var released = await db.Set<RunTask>().CountAsync(t => children.Contains(t.JobId) && t.Released, Ct);
      var completed = await db.Set<RunTask>().CountAsync(t => runs.Select(r => r.RunId).Contains(t.RunId) && t.Status == JobStatus.Succeeded, Ct);
      Assert.Equal(Runs, released);
      Assert.Equal(2 * Runs, completed);
      await Task.Delay(TimeSpan.FromSeconds(1), Ct);
      Assert.All(children, child => Assert.Equal(1, unblocks.For(child)));
      Assert.SkipWhen(firstCompleted.Count == 0 || secondCompleted.Count == 0,
        $"JobCompleted went to one coordinator only ({firstCompleted.Count} / {secondCompleted.Count}), so the cross-coordinator race was not exercised");
    }
    finally
    {
      await Task.WhenAll(first.StopAsync(CancellationToken.None), second.StopAsync(CancellationToken.None));
    }
  }

  private static async Task WaitAsync(IServiceProvider services, Func<TaskFlowDbContext, Task<int>> count, int expected)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(60));
    while (true)
    {
      await using (var scope = services.CreateAsyncScope())
      {
        if (await count(scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>()) == expected)
        {
          return;
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
    }
  }
}

file sealed class UnblockCounter : IConsumeObserver
{
  private readonly ConcurrentDictionary<Guid, int> _byJob = new();

  public int For(Guid jobId) => _byJob.GetValueOrDefault(jobId);

  public Task PreConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;

  public Task PostConsume<T>(ConsumeContext<T> context) where T : class
  {
    if (context.Message is UnblockJob unblock)
    {
      _byJob.AddOrUpdate(unblock.JobId, 1, (_, n) => n + 1);
    }
    return Task.CompletedTask;
  }

  public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class => Task.CompletedTask;
}

file sealed class CompletedCounter : IConsumeObserver
{
  private int _count;

  public int Count => Volatile.Read(ref _count);

  public Task PreConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;

  public Task PostConsume<T>(ConsumeContext<T> context) where T : class
  {
    if (context.Message is JobCompleted)
    {
      Interlocked.Increment(ref _count);
    }
    return Task.CompletedTask;
  }

  public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class => Task.CompletedTask;
}
