using System.Diagnostics.Metrics;

using MassTransit;
using MassTransit.Context;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Consumers;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Logs;
using TaskFlow.Worker.Messaging;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.UnitTests.Worker.Consumers;

public sealed class RunJobConsumerTests
{
  private const string WorkerId = "worker-1";
  private const string Command = "echo hello";
  private const int TimeoutSeconds = 30;
  private const int Attempt = 3;

  private static readonly TimeSpan RunDuration = TimeSpan.FromSeconds(7);

  private static readonly TimeSpan StartCheckTimeout = TimeSpan.FromSeconds(1);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Publishes_JobStarted_then_JobFinished_for_the_same_attempt_and_worker()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out var time);
    using var attemptsLost = AttemptsLostCollector(provider);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var startedAt = time.GetUtcNow();
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var started = Assert.Single(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));

    Assert.Equal(new JobStarted(jobId, Attempt, WorkerId, startedAt, MemoryMiB: 1024, CpuMillis: 1000), started);
    Assert.Equal(
      new JobFinished(jobId, Attempt, WorkerId, JobResult.Succeeded, ExitCode: 0, Error: null, startedAt + RunDuration),
      finished);

    Assert.True(runner.JobStartedPublishedBeforeRun, "JobStarted must be published before the process starts.");
    Assert.Empty(attemptsLost.GetMeasurementSnapshot());
  }

  [Fact]
  public async Task Passes_RunJob_to_the_runner()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var request = Assert.Single(runner.Requests);
    Assert.Equal(new ProcessRunRequest(jobId, Attempt, Command, TimeSpan.FromSeconds(TimeoutSeconds), new AttemptLimits(1024, 1000)), request with { PauseChanged = null });
  }

  [Fact]
  public async Task Limits_of_the_job_replace_the_defaults_of_the_worker()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds, MemoryMiB: 8192, CpuMillis: 250));

    Assert.Equal(new AttemptLimits(8192, 250), Assert.Single(runner.Requests).Limits);
    var started = Assert.Single(Published<JobStarted>(harness));
    Assert.Equal((8192, 250), (started.MemoryMiB, started.CpuMillis));
  }

  [Theory]
  [InlineData(8193, null, "8193 MiB")]
  [InlineData(null, 4001, "4001 CPU")]
  public async Task Job_that_asks_for_more_than_the_worker_allows_fails_without_running(int? memoryMiB, int? cpuMillis, string expected)
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds, MemoryMiB: memoryMiB, CpuMillis: cpuMillis));

    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Failed, finished.Result);
    Assert.Contains(expected, finished.Error, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(JobResult.Failed, 2, null)]
  [InlineData(JobResult.TimedOut, null, "Timed out after 00:00:30.")]
  [InlineData(JobResult.Failed, null, "Cannot start '/bin/sh': No such file or directory")]
  public async Task Reports_the_runner_result_in_JobFinished(JobResult result, int? exitCode, string? error)
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(result, exitCode, error));
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(result, finished.Result);
    Assert.Equal(exitCode, finished.ExitCode);
    Assert.Equal(error, finished.Error);
  }

  [Fact]
  public async Task Redelivered_RunJob_is_reported_as_AttemptLost_and_not_executed()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _, redelivered: true);
    using var attemptsLost = AttemptsLostCollector(provider);
    using var busy = BusyCollector(provider);
    using var duration = DurationCollector(provider);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var lost = Assert.Single(Published<AttemptLost>(harness));
    Assert.Equal(new AttemptLost(jobId, Attempt, WorkerId), lost);
    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
    Assert.Equal(1, Assert.Single(attemptsLost.GetMeasurementSnapshot()).Value);
    Assert.Empty(busy.GetMeasurementSnapshot());
    Assert.Empty(duration.GetMeasurementSnapshot());
  }

  [Theory]
  [InlineData(JobResult.Succeeded, "succeeded")]
  [InlineData(JobResult.Failed, "failed")]
  [InlineData(JobResult.TimedOut, "timed_out")]
  public async Task Executed_attempt_records_its_duration_by_result_and_is_busy_only_while_running(JobResult result, string resultName)
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(result, ExitCode: null, Error: null));
    await using var provider = BuildProvider(runner, out _);
    using var busy = BusyCollector(provider);
    using var duration = DurationCollector(provider);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    long busyDuringRun = 0;
    runner.OnRun = () => busyDuringRun = busy.GetMeasurementSnapshot().Sum(m => m.Value);

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.Equal(1, busyDuringRun);
    Assert.Equal(0, busy.GetMeasurementSnapshot().Sum(m => m.Value));
    var measurement = Assert.Single(duration.GetMeasurementSnapshot());
    Assert.Equal(RunDuration.TotalSeconds, measurement.Value);
    Assert.Equal(resultName, measurement.Tags[WorkerMetrics.ResultTag]);
  }

  [Fact]
  public async Task Runner_that_throws_leaves_the_worker_idle()
  {
    var runner = new ScriptedProcessRunner((_, _, _) => throw new InvalidOperationException("runner broke"));
    await using var provider = BuildProvider(runner, out _);
    using var busy = BusyCollector(provider);
    var harness = await provider.StartTestHarness();

    var exception = await ConsumeWithResultAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.NotNull(exception);
    Assert.Equal(2, busy.GetMeasurementSnapshot().Count);
    Assert.Equal(0, busy.GetMeasurementSnapshot().Sum(m => m.Value));
  }

  [Fact]
  public async Task Job_stopped_by_the_shutdown_deadline_is_reported_as_worker_shutdown()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out var time, lifetime: lifetime);
    var harness = await provider.StartTestHarness();
    _ = provider.GetRequiredService<WorkerShutdownSignal>();
    lifetime.StopApplication();
    var shutdownJobWait = provider.GetRequiredService<IOptions<WorkerShutdownOptions>>().Value.ShutdownJobWait;
    runner.OnRun = () => time.Advance(shutdownJobWait);

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.True(Assert.Single(runner.Tokens).IsCancellationRequested);
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Failed, finished.Result);
    Assert.Equal(RunJobConsumer.WorkerShutdownError, finished.Error);
  }

  [Fact]
  public async Task Canceled_result_without_shutdown_is_not_reported_as_worker_shutdown()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out _, lifetime: lifetime);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Canceled, finished.Result);
    Assert.Equal("Canceled.", finished.Error);
  }

  [Fact]
  public async Task Host_stopping_alone_does_not_cancel_the_running_job()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out _, lifetime: lifetime);
    var harness = await provider.StartTestHarness();
    lifetime.StopApplication();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.False(Assert.Single(runner.Tokens).IsCancellationRequested);
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
  }

  [Fact]
  public async Task Lost_connection_kills_the_attempt_and_publishes_no_JobFinished()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."));
    var watcher = new FakeConnectionWatcher();
    runner.OnRun = () => watcher.Fence!.Trip();
    await using var provider = BuildProvider(runner, out _, watcher: watcher);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.True(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.False(Assert.Single(runner.Tokens).IsCancellationRequested);
    Assert.Single(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
  }

  [Fact]
  public async Task Healthy_connection_does_not_kill_the_attempt()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    var watcher = new FakeConnectionWatcher();
    await using var provider = BuildProvider(runner, out _, watcher: watcher);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.False(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
  }

  [Fact]
  public async Task Cancel_during_the_run_stops_the_process_politely_and_reports_canceled()
  {
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var runner = new ScriptedProcessRunner(async (_, ct, _) =>
    {
      started.SetResult();
      await Task.Delay(Timeout.InfiniteTimeSpan, ct).ContinueWith(_ => { }, TaskScheduler.Default);
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
    });
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();
    var runJobId = NewId.NextGuid();

    await harness.Bus.Publish(new RunJob(jobId, Attempt, Command, TimeoutSeconds), ctx => ctx.MessageId = runJobId, Ct);
    await started.Task.WaitAsync(Ct);
    await harness.Bus.Publish(new CancelJob(jobId), Ct);
    Assert.True(await harness.GetConsumerHarness<RunJobConsumer>().Consumed.Any<RunJob>(x => x.Context.MessageId == runJobId, Ct));

    Assert.True(Assert.Single(runner.Tokens).IsCancellationRequested);
    Assert.False(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.Single(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Canceled, finished.Result);
    Assert.Equal(jobId, finished.JobId);
    Assert.Empty(provider.GetRequiredService<JobCancellationRegistry>().RunningJobIds);
  }

  [Fact]
  public async Task StopAttempt_kills_the_attempt_and_publishes_no_JobFinished()
  {
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var runner = new ScriptedProcessRunner(async (_, _, kill) =>
    {
      started.SetResult();
      await Task.Delay(Timeout.InfiniteTimeSpan, kill).ContinueWith(_ => { }, TaskScheduler.Default);
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Killed.");
    });
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();
    var runJobId = NewId.NextGuid();

    await harness.Bus.Publish(new RunJob(jobId, Attempt, Command, TimeoutSeconds), ctx => ctx.MessageId = runJobId, Ct);
    await started.Task.WaitAsync(Ct);
    var stopId = NewId.NextGuid();
    await harness.Bus.Publish(new StopAttempt(jobId, Attempt), ctx => ctx.MessageId = stopId, Ct);
    Assert.True(await harness.GetConsumerHarness<RunJobConsumer>().Consumed.Any<RunJob>(x => x.Context.MessageId == runJobId, Ct));
    Assert.True(await harness.GetConsumerHarness<StopAttemptConsumer>().Consumed.Any<StopAttempt>(x => x.Context.MessageId == stopId, Ct));

    Assert.True(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.Equal([(jobId, Attempt)], provider.GetRequiredService<FakeAttemptKiller>().Killed);
    Assert.Single(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
    Assert.Empty(provider.GetRequiredService<JobCancellationRegistry>().RunningJobIds);
  }

  [Fact]
  public async Task Attempts_fill_the_slots_and_the_next_one_waits()
  {
    var slots = new WorkerSlotsOptions().Slots;
    using var entered = new SemaphoreSlim(0);
    using var release = new SemaphoreSlim(0);
    var runner = new ScriptedProcessRunner(async (_, _, _) =>
    {
      entered.Release();
      await release.WaitAsync(Ct);
      return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
    });
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    var jobIds = Enumerable.Range(0, slots + 1).Select(_ => Guid.CreateVersion7()).ToList();

    foreach (var jobId in jobIds)
    {
      await harness.Bus.Publish(new RunJob(jobId, Attempt, Command, TimeoutSeconds), Ct);
    }
    for (var i = 0; i < slots; i++)
    {
      Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    Assert.False(await entered.WaitAsync(TimeSpan.FromMilliseconds(300), Ct));
    Assert.Equal(slots, provider.GetRequiredService<JobCancellationRegistry>().RunningJobIds.Count);
    release.Release();
    Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    release.Release(slots);
    foreach (var jobId in jobIds)
    {
      Assert.True(await harness.Published.Any<JobFinished>(x => x.Context.Message.JobId == jobId, Ct));
    }
  }

  [Fact]
  public async Task Duplicate_RunJob_of_a_running_attempt_executes_and_publishes_nothing()
  {
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var runner = new ScriptedProcessRunner(async (_, _, _) =>
    {
      started.TrySetResult();
      await release.Task;
      return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
    });
    var answers = new StartAnswers();
    await using var provider = BuildProvider(runner, out _, answers: answers);
    var harness = await provider.StartTestHarness();
    var message = new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds);

    await harness.Bus.Publish(message, Ct);
    await started.Task.WaitAsync(Ct);
    Assert.Null(await ConsumeWithResultAsync(harness, message));

    Assert.Single(runner.Tokens);
    Assert.Single(answers.Requests);
    Assert.Empty(Published<JobFinished>(harness));
    release.SetResult();
    Assert.True(await harness.Published.Any<JobFinished>(Ct));
    Assert.Single(Published<JobStarted>(harness));
    Assert.Empty(Published<AttemptLost>(harness));
  }

  [Fact]
  public async Task StopAttempt_for_another_attempt_of_the_job_leaves_the_running_one_alone()
  {
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var runner = new ScriptedProcessRunner(async (_, _, _) =>
    {
      started.SetResult();
      await release.Task;
      return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
    });
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();
    var runJobId = NewId.NextGuid();
    var stopId = NewId.NextGuid();

    await harness.Bus.Publish(new RunJob(jobId, Attempt + 1, Command, TimeoutSeconds), ctx => ctx.MessageId = runJobId, Ct);
    await started.Task.WaitAsync(Ct);
    await harness.Bus.Publish(new StopAttempt(jobId, Attempt), ctx => ctx.MessageId = stopId, Ct);
    Assert.True(await harness.GetConsumerHarness<StopAttemptConsumer>().Consumed.Any<StopAttempt>(x => x.Context.MessageId == stopId, Ct));
    release.SetResult();
    Assert.True(await harness.GetConsumerHarness<RunJobConsumer>().Consumed.Any<RunJob>(x => x.Context.MessageId == runJobId, Ct));

    Assert.False(Assert.Single(runner.Kills).IsCancellationRequested);
    Assert.Empty(provider.GetRequiredService<FakeAttemptKiller>().Killed);
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
  }

  [Fact]
  public async Task RunJob_the_saga_answers_canceled_for_is_reported_canceled_and_not_executed()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    var answers = new StartAnswers { Verdict = AttemptStartVerdict.Canceled };
    await using var provider = BuildProvider(runner, out var time, answers: answers);
    var harness = await provider.StartTestHarness();
    using var checks = StartChecksCollector(provider);
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    Assert.Equal([new AttemptStarting(jobId, Attempt, WorkerId)], answers.Requests);
    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(
      new JobFinished(jobId, Attempt, WorkerId, JobResult.Canceled, ExitCode: null, RunJobConsumer.CanceledBeforeStartError, time.GetUtcNow()),
      finished);
    Assert.Equal(["canceled"], checks.GetMeasurementSnapshot().Select(m => (string)m.Tags[WorkerMetrics.VerdictTag]!));
  }

  [Fact]
  public async Task Start_answer_runs_the_attempt_after_the_check()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    var answers = new StartAnswers();
    await using var provider = BuildProvider(runner, out _, answers: answers);
    var harness = await provider.StartTestHarness();
    using var checks = StartChecksCollector(provider);
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    Assert.Equal([new AttemptStarting(jobId, Attempt, WorkerId)], answers.Requests);
    Assert.Single(runner.Requests);
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
    Assert.Equal(["start"], checks.GetMeasurementSnapshot().Select(m => (string)m.Tags[WorkerMetrics.VerdictTag]!));
  }

  [Fact]
  public async Task Stale_answer_executes_and_publishes_nothing()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _, answers: new StartAnswers { Verdict = AttemptStartVerdict.Stale });
    var harness = await provider.StartTestHarness();
    using var busy = BusyCollector(provider);

    Assert.Null(await ConsumeWithResultAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds)));

    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
    Assert.Empty(provider.GetRequiredService<RecordingLogBatchPublisher>().Batches);
    Assert.Empty(busy.GetMeasurementSnapshot());
    Assert.Empty(provider.GetRequiredService<JobCancellationRegistry>().RunningJobIds);
  }

  [Fact]
  public async Task No_answer_within_the_timeout_runs_the_attempt_anyway()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _, answers: new StartAnswers { Verdict = null });
    var harness = await provider.StartTestHarness();
    using var checks = StartChecksCollector(provider);

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.Single(runner.Requests);
    Assert.Single(Published<JobStarted>(harness));
    Assert.Equal(JobResult.Succeeded, Assert.Single(Published<JobFinished>(harness)).Result);
    Assert.Equal([WorkerMetrics.TimeoutVerdict], checks.GetMeasurementSnapshot().Select(m => (string)m.Tags[WorkerMetrics.VerdictTag]!));
  }

  [Fact]
  public async Task No_answer_for_a_job_with_resources_is_reported_as_AttemptLost_and_not_executed()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _, answers: new StartAnswers { Verdict = null });
    using var attemptsLost = AttemptsLostCollector(provider);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds, UsesResources: true));

    Assert.Empty(runner.Requests);
    Assert.Equal(new AttemptLost(jobId, Attempt, WorkerId), Assert.Single(Published<AttemptLost>(harness)));
    Assert.Empty(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
    Assert.Single(attemptsLost.GetMeasurementSnapshot());
  }

  [Fact]
  public async Task Inputs_and_outputs_from_the_saga_go_to_the_runner_and_JobStarted_waits_for_the_inputs()
  {
    var input = new InputDownload(Guid.CreateVersion7(), "inputs", new string('a', 64), new Uri("http://storage/in"), ["a.csv"], "a.csv");
    var output = new OutputUpload("report", "out/report.txt", Guid.CreateVersion7(), new Uri("http://storage/out"));
    var uploaded = new UploadedOutput("report", output.ResourceId, 10, new string('b', 64), ["report.txt"], null);
    ITestHarness? harness = null;
    var startedBeforeInputs = true;
    var runner = new ScriptedProcessRunner(async (request, _, _) =>
    {
      using var glance = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
      try
      {
        startedBeforeInputs = harness!.Published.Select<JobStarted>(glance.Token).Any();
      }
      catch (OperationCanceledException)
      {
        startedBeforeInputs = false;
      }
      await request.BeforeStart!();
      return new ProcessRunResult(JobResult.Failed, 1, null) { Outputs = [uploaded] };
    });
    await using var provider = BuildProvider(runner, out _, answers: new StartAnswers { Inputs = [input], Outputs = [output] });
    harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds, UsesResources: true));

    Assert.False(startedBeforeInputs, "JobStarted must wait until the inputs are downloaded.");
    Assert.Single(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal(JobResult.Failed, finished.Result);
    Assert.Equal([uploaded], finished.Outputs);
  }

  [Fact]
  public async Task Inputs_that_were_not_downloaded_are_reported_as_AttemptLost()
  {
    var input = new InputDownload(Guid.CreateVersion7(), "inputs", new string('a', 64), new Uri("http://storage/in"), ["a.csv"]);
    var runner = new ScriptedProcessRunner((_, _, _) =>
      Task.FromResult(new ProcessRunResult(JobResult.Failed, null, "sha mismatch") { InputsError = "sha mismatch" }));
    await using var provider = BuildProvider(runner, out _, answers: new StartAnswers { Inputs = [input] });
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds, UsesResources: true));

    Assert.Equal(new AttemptLost(jobId, Attempt, WorkerId), Assert.Single(Published<AttemptLost>(harness)));
    Assert.Empty(Published<JobStarted>(harness));
    Assert.Empty(Published<JobFinished>(harness));
  }

  [Fact]
  public async Task CancelJob_while_waiting_for_the_answer_keeps_the_attempt_from_starting()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    var answers = new StartAnswers { Verdict = null };
    await using var provider = BuildProvider(runner, out _, answers: answers);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();
    var runJobId = NewId.NextGuid();

    await harness.Bus.Publish(new RunJob(jobId, Attempt, Command, TimeoutSeconds), ctx => ctx.MessageId = runJobId, Ct);
    await answers.Asked.Task.WaitAsync(Ct);
    await harness.Bus.Publish(new CancelJob(jobId), Ct);
    Assert.True(await harness.GetConsumerHarness<RunJobConsumer>().Consumed.Any<RunJob>(x => x.Context.MessageId == runJobId, Ct));

    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal((JobResult.Canceled, RunJobConsumer.CanceledBeforeStartError), (finished.Result, finished.Error));
  }

  [Fact]
  public async Task Shutdown_deadline_before_the_answer_reports_worker_shutdown_without_running()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    using var lifetime = new FakeHostApplicationLifetime();
    await using var provider = BuildProvider(runner, out var time, lifetime: lifetime, answers: new StartAnswers { Verdict = null });
    var harness = await provider.StartTestHarness();
    _ = provider.GetRequiredService<WorkerShutdownSignal>();
    lifetime.StopApplication();
    time.Advance(provider.GetRequiredService<IOptions<WorkerShutdownOptions>>().Value.ShutdownJobWait);

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.Empty(runner.Requests);
    Assert.Empty(Published<JobStarted>(harness));
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal((JobResult.Failed, RunJobConsumer.WorkerShutdownError), (finished.Result, finished.Error));
    Assert.True(Assert.Single(provider.GetRequiredService<RecordingLogBatchPublisher>().Batches).IsLast);
  }

  public enum CoincidingStop
  {
    Shutdown,
    Timeout,
    ProcessExited,
    LostConnection,
  }

  [Theory]
  [InlineData(CoincidingStop.Shutdown, JobResult.Canceled, "Canceled.")]
  [InlineData(CoincidingStop.Timeout, JobResult.TimedOut, "Timed out after 00:00:30.")]
  [InlineData(CoincidingStop.ProcessExited, JobResult.Succeeded, null)]
  [InlineData(CoincidingStop.LostConnection, null, null)]
  public async Task Cancel_together_with_another_stop_reason_is_reported_by_priority(
    CoincidingStop other, JobResult? expectedResult, string? expectedError)
  {
    using var lifetime = new FakeHostApplicationLifetime();
    var watcher = new FakeConnectionWatcher();
    JobCancellationRegistry? registry = null;
    Action? shutdownDeadline = null;
    var runner = new ScriptedProcessRunner(async (request, _, _) =>
    {
      shutdownDeadline?.Invoke();
      await registry!.CancelAsync(request.JobId);
      return other switch
      {
        CoincidingStop.Shutdown => new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled."),
        CoincidingStop.Timeout => new ProcessRunResult(JobResult.TimedOut, ExitCode: null, "Timed out after 00:00:30."),
        CoincidingStop.ProcessExited => new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null),
        CoincidingStop.LostConnection => Trip(watcher),
        _ => throw new ArgumentOutOfRangeException(nameof(other), other, null),
      };
    });
    await using var provider = BuildProvider(runner, out var time, lifetime: lifetime, watcher: watcher);
    registry = provider.GetRequiredService<JobCancellationRegistry>();
    var harness = await provider.StartTestHarness();
    if (other == CoincidingStop.Shutdown)
    {
      _ = provider.GetRequiredService<WorkerShutdownSignal>();
      lifetime.StopApplication();
      var shutdownJobWait = provider.GetRequiredService<IOptions<WorkerShutdownOptions>>().Value.ShutdownJobWait;
      shutdownDeadline = () => time.Advance(shutdownJobWait);
    }

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    var finished = Published<JobFinished>(harness);
    if (expectedResult is null)
    {
      Assert.Empty(finished);
      return;
    }
    var single = Assert.Single(finished);
    Assert.Equal(expectedResult, single.Result);
    Assert.Equal(expectedError, single.Error);

    static ProcessRunResult Trip(FakeConnectionWatcher watcher)
    {
      watcher.Fence!.Trip();
      return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
    }
  }

  [Fact]
  public async Task Command_output_is_published_and_ends_with_the_end_marker()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null))
    {
      Output = ["one", "two"],
    };
    await using var provider = BuildProvider(runner, out _);
    var harness = await provider.StartTestHarness();
    runner.Harness = harness;
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var batches = provider.GetRequiredService<RecordingLogBatchPublisher>().Batches;
    Assert.All(batches, b => Assert.Equal((jobId, Attempt), (b.JobId, b.Attempt)));
    Assert.Equal(["one", "two"], batches.SelectMany(b => b.Lines).Select(l => l.Text));
    Assert.True(batches[^1].IsLast);
    Assert.Single(batches, b => b.IsLast);
    Assert.Single(Published<JobFinished>(harness));
  }

  [Fact]
  public async Task Job_canceled_before_start_writes_only_the_end_marker()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    await using var provider = BuildProvider(runner, out _, answers: new StartAnswers { Verdict = AttemptStartVerdict.Canceled });
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();

    await ConsumeAsync(harness, new RunJob(jobId, Attempt, Command, TimeoutSeconds));

    var batch = Assert.Single(provider.GetRequiredService<RecordingLogBatchPublisher>().Batches);
    Assert.True(batch.IsLast);
    Assert.Empty(batch.Lines);
    Assert.Equal(JobResult.Canceled, Assert.Single(Published<JobFinished>(harness)).Result);
  }

  [Fact]
  public async Task Lost_connection_writes_no_end_marker()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Canceled, ExitCode: null, Error: "Canceled."))
    {
      Output = ["partial"],
    };
    var watcher = new FakeConnectionWatcher();
    runner.OnRun = () => watcher.Fence!.Trip();
    await using var provider = BuildProvider(runner, out _, watcher: watcher);
    var harness = await provider.StartTestHarness();

    await ConsumeAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.DoesNotContain(provider.GetRequiredService<RecordingLogBatchPublisher>().Batches, b => b.IsLast);
    Assert.Empty(Published<JobFinished>(harness));
  }

  [Fact]
  public async Task Broken_log_publisher_does_not_change_the_job_result()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null))
    {
      Output = ["one", "two"],
    };
    await using var provider = BuildProvider(runner, out _);
    provider.GetRequiredService<RecordingLogBatchPublisher>().SendGate =
      Task.FromException(new InvalidOperationException("broken publisher"));
    var harness = await provider.StartTestHarness();

    var consumed = await ConsumeWithResultAsync(harness, new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds));

    Assert.Null(consumed);
    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal((JobResult.Succeeded, (int?)0), (finished.Result, finished.ExitCode));
  }

  [Fact]
  public async Task Hanging_log_stream_delays_JobFinished_by_at_most_the_flush_timeout_and_keeps_the_result()
  {
    var runner = new FakeProcessRunner(new ProcessRunResult(JobResult.Failed, ExitCode: 3, Error: null))
    {
      Output = ["output nobody will read"],
    };
    await using var provider = BuildProvider(runner, out var time);
    provider.GetRequiredService<RecordingLogBatchPublisher>().Behavior =
      (_, ct) => RecordingLogBatchPublisher.HangUntilCanceled(ct);
    var flushTimeout = provider.GetRequiredService<IOptions<LogPumpOptions>>().Value.FlushTimeout;
    var harness = await provider.StartTestHarness();
    var messageId = NewId.NextGuid();
    var startedAt = time.GetUtcNow();

    await harness.Bus.Publish(new RunJob(Guid.CreateVersion7(), Attempt, Command, TimeoutSeconds), ctx => ctx.MessageId = messageId, Ct);
    var consumed = harness.GetConsumerHarness<RunJobConsumer>().Consumed.Any<RunJob>(x => x.Context.MessageId == messageId, Ct);
    while (!consumed.IsCompleted)
    {
      time.Advance(TimeSpan.FromMilliseconds(250));
      await Task.Delay(TimeSpan.FromMilliseconds(10), Ct);
    }
    Assert.True(await consumed);

    var finished = Assert.Single(Published<JobFinished>(harness));
    Assert.Equal((JobResult.Failed, (int?)3), (finished.Result, finished.ExitCode));
    Assert.InRange(finished.FinishedAt - startedAt, RunDuration + flushTimeout, RunDuration + flushTimeout + TimeSpan.FromSeconds(1));
  }

  private static MetricCollector<long> AttemptsLostCollector(IServiceProvider provider) =>
    new(provider.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.AttemptsLostName);

  private static MetricCollector<long> StartChecksCollector(IServiceProvider provider) =>
    new(provider.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.StartChecksName);

  private static MetricCollector<long> BusyCollector(IServiceProvider provider) =>
    new(provider.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.BusyName);

  private static MetricCollector<double> DurationCollector(IServiceProvider provider) =>
    new(provider.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, WorkerMetrics.DurationName);

  private static ServiceProvider BuildProvider(IProcessRunner runner, out FakeTimeProvider time, bool redelivered = false, IHostApplicationLifetime? lifetime = null, IConnectionWatcher? watcher = null, StartAnswers? answers = null)
  {
    time = new FakeTimeProvider();
    if (runner is FakeProcessRunner fake)
    {
      fake.Time = time;
    }
    return new ServiceCollection()
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.DisableUsageTelemetry();
        cfg.AddConsumer<RunJobConsumer, RunJobConsumerDefinition>(c =>
        {
          if (redelivered)
          {
            c.Message<RunJob>(m => m.UseFilter(new SimulateRedeliveryFilter()));
          }
        });
        cfg.AddConsumer<CancelJobConsumer, CancelJobConsumerDefinition>();
        cfg.AddConsumer<StopAttemptConsumer, StopAttemptConsumerDefinition>();
        cfg.AddConsumer<FakeSagaStartCheck>();
        cfg.AddRequestClient<AttemptStarting>();
      })
      .AddSingleton(answers ?? new StartAnswers())
      .AddScoped<IAttemptStartCheck, SagaAttemptStartCheck>()
      .Configure<JobCancellationOptions>(o => o.StartCheckTimeout = StartCheckTimeout)
      .AddSingleton<IProcessRunner>(runner)
      .AddSingleton<FakeAttemptKiller>()
      .AddSingleton<IAttemptKiller>(sp => sp.GetRequiredService<FakeAttemptKiller>())
      .AddSingleton<RecordingLogBatchPublisher>()
      .AddSingleton<ILogBatchPublisher>(sp => sp.GetRequiredService<RecordingLogBatchPublisher>())
      .AddSingleton<ILogPumpFactory, LogPumpFactory>()
      .AddSingleton(new WorkerIdentity(WorkerId))
      .AddMetrics()
      .AddSingleton<WorkerMetrics>()
      .AddSingleton(lifetime ?? new FakeHostApplicationLifetime())
      .AddSingleton<WorkerShutdownSignal>()
      .AddSingleton(watcher ?? new ConnectionWatcher(time))
      .AddOptions()
      .AddSingleton<TimeProvider>(time)
      .AddSingleton<JobCancellationRegistry>()
      .AddSingleton<AttemptTerminals>()
      .AddSingleton<SandboxHolds>()
      .BuildServiceProvider(validateScopes: true);
  }

  private static async Task ConsumeAsync(ITestHarness harness, RunJob message)
  {
    var messageId = NewId.NextGuid();
    await harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);

    var consumer = harness.GetConsumerHarness<RunJobConsumer>();
    Assert.True(await consumer.Consumed.Any<RunJob>(x => x.Context.MessageId == messageId, Ct));
  }

  private static async Task<Exception?> ConsumeWithResultAsync(ITestHarness harness, RunJob message)
  {
    var messageId = NewId.NextGuid();
    await harness.Bus.Publish(message, ctx => ctx.MessageId = messageId, Ct);

    var consumer = harness.GetConsumerHarness<RunJobConsumer>();
    Assert.True(await consumer.Consumed.Any<RunJob>(x => x.Context.MessageId == messageId, Ct));
    return consumer.Consumed.Select<RunJob>(x => x.Context.MessageId == messageId, Ct).First().Exception;
  }

  private static List<T> Published<T>(ITestHarness harness)
    where T : class =>
    [.. harness.Published.Select<T>(Ct).Select(x => x.Context.Message)];

  private sealed class FakeProcessRunner(ProcessRunResult result) : IProcessRunner
  {
    private readonly List<ProcessRunRequest> _requests = [];

    public ITestHarness? Harness { get; set; }

    public FakeTimeProvider? Time { get; set; }

    public IReadOnlyList<ProcessRunRequest> Requests => _requests;

    public List<CancellationToken> Tokens { get; } = [];

    public List<CancellationToken> Kills { get; } = [];

    public Action? OnRun { get; set; }

    public string[] Output { get; set; } = [];

    public bool JobStartedPublishedBeforeRun { get; private set; }

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      _requests.Add(request);
      Tokens.Add(ct);
      Kills.Add(kill);
      foreach (var line in Output)
      {
        await output.WriteLineAsync(OutputStream.Stdout, line, ct);
      }
      OnRun?.Invoke();
      JobStartedPublishedBeforeRun = Harness?.Published.Select<JobStarted>(ct).Any() ?? false;
      Time?.Advance(RunDuration);
      return result;
    }
  }

  private sealed class ScriptedProcessRunner(
    Func<ProcessRunRequest, CancellationToken, CancellationToken, Task<ProcessRunResult>> script) : IProcessRunner
  {
    public List<CancellationToken> Tokens { get; } = [];

    public List<CancellationToken> Kills { get; } = [];

    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      Tokens.Add(ct);
      Kills.Add(kill);
      return script(request, ct, kill);
    }
  }

  private sealed class SimulateRedeliveryFilter : IFilter<ConsumeContext<RunJob>>
  {
    public Task Send(ConsumeContext<RunJob> context, IPipe<ConsumeContext<RunJob>> next) =>
      next.Send(new RedeliveredConsumeContext(context));

    public void Probe(ProbeContext context) => context.CreateFilterScope("simulateRedelivery");
  }

  private sealed class RedeliveredConsumeContext(ConsumeContext<RunJob> context)
    : ConsumeContextProxy<RunJob>(context), ConsumeContext<RunJob>
  {
    private readonly ReceiveContext _receiveContext = new RedeliveredReceiveContext(context.ReceiveContext);

    ReceiveContext ConsumeContext.ReceiveContext => _receiveContext;
  }

  private sealed class RedeliveredReceiveContext(ReceiveContext context) : ReceiveContextProxy(context), ReceiveContext
  {
    bool ReceiveContext.Redelivered => true;
  }

  private sealed class StartAnswers
  {
    public AttemptStartVerdict? Verdict { get; init; } = AttemptStartVerdict.Start;

    public IReadOnlyList<InputDownload>? Inputs { get; init; }

    public IReadOnlyList<OutputUpload>? Outputs { get; init; }

    public List<AttemptStarting> Requests { get; } = [];

    public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
  }

  private sealed class FakeSagaStartCheck(StartAnswers answers) : IConsumer<AttemptStarting>
  {
    public async Task Consume(ConsumeContext<AttemptStarting> context)
    {
      answers.Requests.Add(context.Message);
      answers.Asked.TrySetResult();
      if (answers.Verdict is { } verdict)
      {
        await context.RespondAsync(new AttemptStartDecision(context.Message.JobId, context.Message.Attempt, verdict, answers.Inputs, answers.Outputs));
      }
    }
  }

  private sealed class FakeAttemptKiller : IAttemptKiller
  {
    public System.Collections.Concurrent.ConcurrentQueue<(Guid JobId, int Attempt)> Killed { get; } = new();

    public Task<bool> KillAsync(Guid jobId, int attempt, CancellationToken ct)
    {
      Killed.Enqueue((jobId, attempt));
      return Task.FromResult(true);
    }
  }

  private sealed class FakeConnectionWatcher : IConnectionWatcher
  {
    public ConnectionFence? Fence { get; private set; }

    public ConnectionFence Watch(ReceiveContext delivery) => Fence = new ConnectionFence(channel: null);
  }
}
