using System.Diagnostics.Metrics;

using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Sagas;
using TaskFlow.Persistence.Entities;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Fixtures;

public sealed class RunStateMachineHarness : IAsyncDisposable
{
  private readonly ServiceProvider _provider;

  private RunStateMachineHarness(ServiceProvider provider, ITestHarness harness, FakeTimeProvider time)
  {
    _provider = provider;
    Harness = harness;
    Time = time;
    Runs = harness.GetSagaStateMachineHarness<RunStateMachine, RunState>();
    Jobs = harness.GetSagaStateMachineHarness<JobStateMachine, JobState>();
  }

  public ITestHarness Harness { get; }

  public ISagaStateMachineTestHarness<RunStateMachine, RunState> Runs { get; }

  public ISagaStateMachineTestHarness<JobStateMachine, JobState> Jobs { get; }

  public FakeTimeProvider Time { get; }

  public IMeterFactory Meters => _provider.GetRequiredService<IMeterFactory>();

  public FakeLogCollector Logs => _provider.GetRequiredService<FakeLogger<RunStateMachine>>().Collector;

  public static async Task<RunStateMachineHarness> StartAsync()
  {
    var time = new FakeTimeProvider();
    var provider = new ServiceCollection()
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.DisableUsageTelemetry();
        cfg.SetTestTimeouts(testTimeout: TimeSpan.FromSeconds(30), testInactivityTimeout: TimeSpan.FromSeconds(5));
        cfg.AddSagaStateMachine<JobStateMachine, JobState>().InMemoryRepository();
        cfg.AddSagaStateMachine<RunStateMachine, RunState>().InMemoryRepository();
      })
      .AddSingleton<TimeProvider>(time)
      .AddSingleton<FakeLogger<RunStateMachine>>()
      .AddSingleton<ILogger<RunStateMachine>>(sp => sp.GetRequiredService<FakeLogger<RunStateMachine>>())
      .AddMetrics()
      .AddJobMetrics()
      .AddRunMetrics()
      .BuildServiceProvider(validateScopes: true);

    try
    {
      var harness = await provider.StartTestHarness();
      return new RunStateMachineHarness(provider, harness, time);
    }
    catch
    {
      await provider.DisposeAsync();
      throw;
    }
  }

  public SeededRun SeedRun(params (string Key, string[] DependsOn, TriggerRule Rule)[] tasks) => SeedRun([], tasks);

  public SeededRun SeedRun(string[] running, params (string Key, string[] DependsOn, TriggerRule Rule)[] tasks) =>
    SeedRun(running, configure: null, tasks);

  public SeededRun SeedRun(
    string[] running,
    Action<RunState, IReadOnlyDictionary<string, Guid>>? configure,
    params (string Key, string[] DependsOn, TriggerRule Rule)[] tasks)
  {
    var runId = Guid.CreateVersion7();
    var now = Time.GetUtcNow();
    var ids = tasks.ToDictionary(t => t.Key, _ => Guid.CreateVersion7());

    foreach (var (key, dependsOn, rule) in tasks)
    {
      Harness.AddSagaInstance<JobState>(ids[key], job =>
      {
        job.CurrentState = dependsOn.Length == 0 ? JobStatus.Scheduled : JobStatus.Blocked;
        job.Command = $"echo {key}";
        job.TimeoutSeconds = 60;
        job.StartAt = now;
        job.DueAt = dependsOn.Length == 0 ? now : null;
        job.CreatedAt = now;
        job.UpdatedAt = now;
        job.RunId = runId;
        job.TaskKey = key;
        job.TriggerRule = rule;
        if (running.Contains(key))
        {
          job.CurrentState = JobStatus.Running;
          job.DueAt = null;
          job.CurrentAttempt = 1;
          job.Attempts.Add(new JobAttempt { JobId = ids[key], Attempt = 1, StartedAt = now });
        }
      });
    }

    Harness.AddSagaInstance<RunState>(runId, run =>
    {
      run.CurrentState = "running";
      run.CreatedAt = now;
      run.UpdatedAt = now;
      run.Tasks = [.. tasks.Select(t => new RunTask { RunId = runId, JobId = ids[t.Key], TaskKey = t.Key, TriggerRule = t.Rule })];
      run.Edges = [.. tasks.SelectMany(t => t.DependsOn.Select(parent => new JobEdge { RunId = runId, ParentId = ids[parent], ChildId = ids[t.Key] }))];
      configure?.Invoke(run, ids);
    });

    return new SeededRun(runId, ids);
  }

  public async ValueTask DisposeAsync()
  {
    await _provider.DisposeAsync();
  }
}

public sealed record SeededRun(Guid RunId, IReadOnlyDictionary<string, Guid> Ids)
{
  public Guid this[string key] => Ids[key];
}
