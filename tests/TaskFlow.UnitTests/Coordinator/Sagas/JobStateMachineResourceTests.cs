using System.Collections.Concurrent;

using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

using JobStateMachine = TaskFlow.Coordinator.Sagas.JobStateMachine;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineResourceTests
{
  private const string WorkerId = "worker-1";
  private static readonly Uri InputUrl = new("http://storage/taskflow/resources/input?get");
  private static readonly Uri OutputUrl = new("http://storage/taskflow/resources/output?put");

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private sealed class FakeResources : IJobResources
  {
    public ConcurrentQueue<string> Calls { get; } = new();

    public Task<AttemptResources> PrepareAttemptAsync(JobState job, CancellationToken ct)
    {
      Calls.Enqueue($"prepare {job.CurrentAttempt}");
      return Task.FromResult(new AttemptResources(
        [new InputDownload(job.Inputs[0].ResourceId!.Value, job.Inputs[0].Path, ResourceKind.File, new string('a', 64), InputUrl)],
        [new OutputUpload(job.Outputs[0].Name, job.Outputs[0].Path, Guid.CreateVersion7(), OutputUrl)],
        []));
    }

    public Task CompleteOutputsAsync(JobState job, JobFinished finished, CancellationToken ct)
    {
      Calls.Enqueue($"complete {finished.Attempt} {finished.Outputs?.Count ?? 0}");
      return Task.CompletedTask;
    }

    public Task ExpireEarlierOutputsAsync(JobState job, CancellationToken ct)
    {
      Calls.Enqueue($"expire {job.CurrentAttempt}");
      return Task.CompletedTask;
    }

    public IReadOnlyList<CompletedOutput> Ready { get; set; } = [];

    public Task<IReadOnlyList<CompletedOutput>> ReadyOutputsAsync(JobState job, CancellationToken ct)
    {
      Calls.Enqueue($"ready {job.CurrentAttempt}");
      return Task.FromResult(Ready);
    }
  }

  private static Guid Seed(JobStateMachineHarness harness, Func<JobStateMachine, State> state, int attempt, Action<JobState>? configure = null)
  {
    var jobId = Guid.CreateVersion7();
    var now = harness.Time.GetUtcNow();
    harness.Seed(jobId, job =>
    {
      job.CurrentState = state(harness.Machine).Name;
      job.Command = "make";
      job.TimeoutSeconds = 60;
      job.MaxAttempts = 3;
      job.AttemptLimit = 3;
      job.RetryOn = RetryOn.Failed | RetryOn.Lost;
      job.CurrentAttempt = attempt;
      job.StartAt = now;
      job.CreatedAt = now;
      job.UpdatedAt = now;
      for (var n = 1; n <= attempt; n++)
      {
        job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = n });
      }
      job.Inputs.Add(new JobInput { JobId = jobId, ResourceId = Guid.CreateVersion7(), Path = "inputs/data.csv" });
      job.Outputs.Add(new JobOutput { Name = "dist", Path = "dist" });
      configure?.Invoke(job);
    });
    return jobId;
  }

  private static async Task<AttemptStartDecision> AskAsync(JobStateMachineHarness harness, Guid jobId, int attempt = 1)
  {
    var client = harness.Harness.GetRequestClient<AttemptStarting>();
    return (await client.GetResponse<AttemptStartDecision>(new AttemptStarting(jobId, attempt, WorkerId), Ct)).Message;
  }

  private static async Task PublishAndWaitAsync<T>(JobStateMachineHarness harness, T message)
    where T : class
  {
    var messageId = NewId.NextGuid();
    await harness.Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);
    Assert.True(await harness.Harness.Consumed.Any<T>(x => x.Context.MessageId == messageId, Ct));
  }

  [Fact]
  public async Task Started_attempt_gets_its_input_and_output_urls()
  {
    var resources = new FakeResources();
    await using var harness = await JobStateMachineHarness.StartAsync(resources);
    var jobId = Seed(harness, m => m.Queued, attempt: 1);

    var decision = await AskAsync(harness, jobId);

    Assert.Equal(AttemptStartVerdict.Start, decision.Verdict);
    Assert.Equal(InputUrl, Assert.Single(decision.Inputs!).Url);
    Assert.Equal(("dist", OutputUrl), (Assert.Single(decision.Outputs!).Name, decision.Outputs![0].Url));
    Assert.Equal(["prepare 1"], resources.Calls);
  }

  [Theory]
  [InlineData(true, false)]
  [InlineData(false, true)]
  public async Task Canceled_or_stale_attempt_gets_no_urls(bool canceled, bool staleAttempt)
  {
    var resources = new FakeResources();
    await using var harness = await JobStateMachineHarness.StartAsync(resources);
    var jobId = Seed(harness, m => m.Queued, attempt: 2,
      job => job.CancelRequestedAt = canceled ? harness.Time.GetUtcNow() : null);

    var decision = await AskAsync(harness, jobId, attempt: staleAttempt ? 1 : 2);

    Assert.Equal(canceled ? AttemptStartVerdict.Canceled : AttemptStartVerdict.Stale, decision.Verdict);
    Assert.Null(decision.Inputs);
    Assert.Null(decision.Outputs);
    Assert.Empty(resources.Calls);
  }

  [Fact]
  public async Task Job_without_resources_answers_without_touching_them()
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Seed(harness, m => m.Queued, attempt: 1, job =>
    {
      job.Inputs.Clear();
      job.Outputs.Clear();
    });

    var decision = await AskAsync(harness, jobId);

    Assert.Equal((AttemptStartVerdict.Start, null, null), (decision.Verdict, decision.Inputs, decision.Outputs));
  }

  [Fact]
  public async Task Result_completes_the_outputs_of_its_attempt_and_the_next_attempt_expires_them()
  {
    var resources = new FakeResources();
    await using var harness = await JobStateMachineHarness.StartAsync(resources);
    var jobId = Seed(harness, m => m.Running, attempt: 1);
    var uploaded = new UploadedOutput("dist", Guid.CreateVersion7(), ResourceKind.Directory, 10, new string('b', 64), null);

    await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 1, null, harness.Time.GetUtcNow(), [uploaded]));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Retrying));
    await PublishAndWaitAsync(harness, new JobDue(jobId));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Queued));

    Assert.Equal(["complete 1 1", "expire 2"], resources.Calls);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task RunJob_tells_the_worker_whether_the_job_uses_resources(bool withResources)
  {
    await using var harness = await JobStateMachineHarness.StartAsync(new FakeResources());
    var jobId = Seed(harness, m => m.Scheduled, attempt: 0, job =>
    {
      if (!withResources)
      {
        job.Inputs.Clear();
        job.Outputs.Clear();
      }
    });

    await PublishAndWaitAsync(harness, new JobDue(jobId));

    var sent = harness.Harness.Sent.Select<RunJob>(x => x.Context.Message.JobId == jobId, Ct).Single().Context.Message;
    Assert.Equal(withResources, sent.UsesResources);
  }

  [Fact]
  public async Task Unblock_replaces_the_inputs_from_parents_and_keeps_its_own()
  {
    await using var harness = await JobStateMachineHarness.StartAsync(new FakeResources());
    var own = Guid.CreateVersion7();
    var jobId = Seed(harness, m => m.Blocked, attempt: 0, job =>
    {
      job.RunId = Guid.CreateVersion7();
      job.Inputs.Clear();
      job.Inputs.Add(new JobInput { JobId = job.CorrelationId, ResourceId = own, Path = "inputs/own" });
      job.Inputs.Add(new JobInput { JobId = job.CorrelationId, ResourceId = Guid.CreateVersion7(), Path = "inputs/old/gone", ParentKey = "old", OutputName = "gone", ParentStatus = "failed" });
    });
    var dist = Guid.CreateVersion7();

    await PublishAndWaitAsync(harness, new UnblockJob(jobId, [new ParentInput("build", "dist", "succeeded", dist), new ParentInput("test", "report", "canceled", null)]));
    Assert.Equal(jobId, await harness.Saga.Exists(jobId, m => m.Scheduled));

    var inputs = harness.Saga.Sagas.Contains(jobId)!.Inputs.OrderBy(input => input.Path, StringComparer.Ordinal).ToList();
    Assert.Equal(
      [
        ("inputs/build/dist", (Guid?)dist, (string?)"build", (string?)"succeeded"),
        ("inputs/own", own, null, null),
        ("inputs/test/report", null, "test", "canceled"),
      ],
      inputs.Select(input => (input.Path, input.ResourceId, input.ParentKey, input.ParentStatus)));
  }

  [Fact]
  public async Task Finished_task_reports_the_ready_outputs_of_its_last_attempt_to_the_run()
  {
    var dist = Guid.CreateVersion7();
    var resources = new FakeResources { Ready = [new CompletedOutput("dist", dist)] };
    await using var harness = await JobStateMachineHarness.StartAsync(resources);
    var runId = Guid.CreateVersion7();
    var jobId = Seed(harness, m => m.Running, attempt: 1, job =>
    {
      job.RunId = runId;
      job.RetryOn = RetryOn.None;
    });

    await PublishAndWaitAsync(harness, new JobFinished(jobId, 1, WorkerId, JobResult.Failed, 1, null, harness.Time.GetUtcNow()));

    Assert.True(await harness.Harness.Published.Any<JobCompleted>(x => x.Context.Message.JobId == jobId, Ct));
    var completed = harness.Harness.Published.Select<JobCompleted>(x => x.Context.Message.JobId == jobId, Ct).Single().Context.Message;
    Assert.Equal((runId, "failed"), (completed.RunId, completed.Status));
    Assert.Equal([new CompletedOutput("dist", dist)], completed.Outputs);
  }
}
