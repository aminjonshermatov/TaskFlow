using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.ServiceDefaults.Messaging;

namespace TaskFlow.UnitTests.ServiceDefaults;

public sealed class JobCorrelationTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<string> Messages => [.. Factories.Keys];

  private static readonly Dictionary<string, Func<Guid, object>> Factories = new()
  {
    [nameof(JobDue)] = id => new JobDue(id),
    [nameof(RunJob)] = id => new RunJob(id, 1, "echo hi", 10),
    [nameof(JobStarted)] = id => new JobStarted(id, 1, "worker", DateTimeOffset.UnixEpoch),
    [nameof(JobFinished)] = id => new JobFinished(id, 1, "worker", JobResult.Succeeded, 0, null, DateTimeOffset.UnixEpoch),
    [nameof(AttemptLost)] = id => new AttemptLost(id, 1, "worker"),
    [nameof(CancelJobRequested)] = id => new CancelJobRequested(id),
    [nameof(CancelJob)] = id => new CancelJob(id),
    [nameof(JobStatusChanged)] = id => new JobStatusChanged(id, "queued", 1),
  };

  [Theory]
  [MemberData(nameof(Messages))]
  public async Task Message_of_a_job_carries_the_job_id_as_correlation_id(string message)
  {
    await using var provider = new ServiceCollection()
      .AddMassTransitTestHarness(x =>
      {
        x.DisableUsageTelemetry();
        x.UsingInMemory((ctx, cfg) =>
        {
          cfg.UseJobIdAsCorrelationId();
          cfg.ConfigureEndpoints(ctx);
        });
      })
      .BuildServiceProvider(validateScopes: true);
    var harness = await provider.StartTestHarness();
    var jobId = Guid.CreateVersion7();

    await harness.Bus.Publish(Factories[message](jobId), Ct);

    var published = await harness.Published.SelectAsync(_ => true, Ct).FirstAsync(Ct);
    Assert.Equal(jobId, published.Context.CorrelationId);
  }
}
