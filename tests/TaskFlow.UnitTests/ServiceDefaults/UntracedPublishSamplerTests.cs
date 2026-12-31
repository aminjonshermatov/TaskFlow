using System.Diagnostics;

using MassTransit;

using Microsoft.Extensions.DependencyInjection;

using OpenTelemetry;
using OpenTelemetry.Trace;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Terminals;
using TaskFlow.Contracts.Workers;
using TaskFlow.ServiceDefaults.Tracing;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.UnitTests.ServiceDefaults;

[Collection(nameof(CreatesTracerProvider))]
public sealed class UntracedPublishSamplerTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Theory]
  [InlineData("TaskFlow.Contracts.Workers:WorkerHeartbeat send", SamplingDecision.Drop)]
  [InlineData("urn:message:TaskFlow.Contracts.Workers:WorkerHeartbeat send", SamplingDecision.Drop)]
  [InlineData("TaskFlow.Contracts.Workers:WorkerHeartbeat receive", SamplingDecision.RecordAndSample)]
  [InlineData("TaskFlow.Contracts.Jobs:JobDue send", SamplingDecision.RecordAndSample)]
  [InlineData("terminal-0197-output send", SamplingDecision.Drop)]
  [InlineData("dispatch job", SamplingDecision.RecordAndSample)]
  public void Decision_DependsOnTheSendSpanName(string name, SamplingDecision expected)
  {
    var sampler = new UntracedPublishSampler([typeof(WorkerHeartbeat)], [TerminalQueues.Prefix], new AlwaysOnSampler());

    Assert.Equal(expected, sampler.ShouldSample(Root(name)).Decision);
  }

  [Fact]
  public void OtherSpans_AreDecidedByTheInnerSampler()
  {
    var sampler = new UntracedPublishSampler([typeof(WorkerHeartbeat)], [TerminalQueues.Prefix], new AlwaysOffSampler());

    Assert.Equal(SamplingDecision.Drop, sampler.ShouldSample(Root("dispatch job")).Decision);
  }

  private static SamplingParameters Root(string name) =>
    new(default, ActivityTraceId.CreateRandom(), name, ActivityKind.Producer);

  [Fact]
  public async Task UntracedPublish_DropsTheWholeTrace_OtherPublishIsRecorded()
  {
    var spans = new CollectedSpans();
    using var tracerProvider = Sdk.CreateTracerProviderBuilder()
      .AddSource("MassTransit")
      .SetSampler(new ParentBasedSampler(new UntracedPublishSampler([typeof(WorkerHeartbeat)], [TerminalQueues.Prefix], new AlwaysOnSampler())))
      .AddProcessor(spans.CreateProcessor())
      .Build();

    var heartbeatConsumed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var jobDueConsumed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var provider = new ServiceCollection()
      .AddSingleton(new Probe(heartbeatConsumed, jobDueConsumed))
      .AddMassTransit(x =>
      {
        x.DisableUsageTelemetry();
        x.AddConsumer<HeartbeatProbeConsumer>();
        x.AddConsumer<JobDueProbeConsumer>();
        x.UsingInMemory((ctx, cfg) => cfg.ConfigureEndpoints(ctx));
      })
      .BuildServiceProvider();
    var bus = provider.GetRequiredService<IBusControl>();
    await bus.StartAsync(Ct);
    try
    {
      var heartbeat = new WorkerHeartbeat($"sampler-test-{Guid.CreateVersion7()}", "host", DateTimeOffset.UnixEpoch);
      var jobId = Guid.CreateVersion7();

      await bus.Publish(heartbeat, Ct);
      Assert.False(await heartbeatConsumed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));

      await bus.Publish(new JobDue(jobId), Ct);
      Assert.True(await jobDueConsumed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));

      var jobDueSend = await spans.WaitForAsync(
        span => span.Kind == ActivityKind.Producer && span.DisplayName.Contains(":JobDue", StringComparison.Ordinal),
        TimeSpan.FromSeconds(10), Ct);
      await spans.WaitForAsync(
        span => span.Kind == ActivityKind.Consumer && span.TraceId == jobDueSend.TraceId,
        TimeSpan.FromSeconds(10), Ct);
      Assert.DoesNotContain(spans.All, span => span.DisplayName.Contains("WorkerHeartbeat", StringComparison.Ordinal));
    }
    finally
    {
      await bus.StopAsync(CancellationToken.None);
    }
  }

  private sealed record Probe(TaskCompletionSource<bool> Heartbeat, TaskCompletionSource<bool> JobDue);

  private sealed class HeartbeatProbeConsumer(Probe probe) : IConsumer<WorkerHeartbeat>
  {
    public Task Consume(ConsumeContext<WorkerHeartbeat> context)
    {
      probe.Heartbeat.TrySetResult(Activity.Current?.Recorded ?? false);
      return Task.CompletedTask;
    }
  }

  private sealed class JobDueProbeConsumer(Probe probe) : IConsumer<JobDue>
  {
    public Task Consume(ConsumeContext<JobDue> context)
    {
      probe.JobDue.TrySetResult(Activity.Current?.Recorded ?? false);
      return Task.CompletedTask;
    }
  }
}
