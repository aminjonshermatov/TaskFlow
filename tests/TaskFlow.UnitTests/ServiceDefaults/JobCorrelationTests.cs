using System.Reflection;
using System.Runtime.CompilerServices;

using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.ServiceDefaults.Messaging;

namespace TaskFlow.UnitTests.ServiceDefaults;

public sealed class JobCorrelationTests
{
  private const string JobIdProperty = nameof(JobDue.JobId);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<Type> MessagesOfAJob => [.. typeof(JobDue).Assembly.GetExportedTypes()
    .Where(type => type is { IsClass: true, IsAbstract: false } && type != typeof(LogBatch))
    .Where(type => type.GetProperty(JobIdProperty)?.PropertyType == typeof(Guid))];

  [Theory]
  [MemberData(nameof(MessagesOfAJob))]
  public async Task Message_of_a_job_carries_the_job_id_as_correlation_id(Type messageType)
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
    var message = RuntimeHelpers.GetUninitializedObject(messageType);
    messageType.GetProperty(JobIdProperty, BindingFlags.Public | BindingFlags.Instance)!.SetValue(message, jobId);

    await harness.Bus.Publish(message, messageType, Ct);

    var published = await harness.Published.SelectAsync(_ => true, Ct).FirstAsync(Ct);
    Assert.Equal(jobId, published.Context.CorrelationId);
  }
}
