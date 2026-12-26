using System.Reflection;
using System.Runtime.CompilerServices;

using MassTransit;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.Contracts.Runs;
using TaskFlow.ServiceDefaults.Messaging;

namespace TaskFlow.UnitTests.ServiceDefaults;

public sealed class JobCorrelationTests
{
  private const string JobIdProperty = nameof(JobDue.JobId);
  private const string RunIdProperty = nameof(JobCompleted.RunId);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static IEnumerable<Type> Messages => typeof(JobDue).Assembly.GetExportedTypes()
    .Where(type => type is { IsClass: true, IsAbstract: false } && type != typeof(LogBatch));

  private static bool Has(Type type, string property) => type.GetProperty(property)?.PropertyType == typeof(Guid);

  public static TheoryData<Type> MessagesOfAJob => [.. Messages.Where(type => Has(type, JobIdProperty) && !Has(type, RunIdProperty))];

  public static TheoryData<Type> MessagesOfARun => [.. Messages.Where(type => Has(type, RunIdProperty))];

  [Theory]
  [MemberData(nameof(MessagesOfAJob))]
  public Task Message_of_a_job_carries_the_job_id_as_correlation_id(Type messageType) =>
    AssertCorrelatedByAsync(messageType, JobIdProperty);

  [Theory]
  [MemberData(nameof(MessagesOfARun))]
  public Task Message_of_a_run_carries_the_run_id_as_correlation_id(Type messageType) =>
    AssertCorrelatedByAsync(messageType, RunIdProperty);

  private static async Task AssertCorrelatedByAsync(Type messageType, string idProperty)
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
    var id = Guid.CreateVersion7();
    var message = RuntimeHelpers.GetUninitializedObject(messageType);
    foreach (var property in new[] { JobIdProperty, RunIdProperty })
    {
      if (Has(messageType, property))
      {
        messageType.GetProperty(property, BindingFlags.Public | BindingFlags.Instance)!
          .SetValue(message, property == idProperty ? id : Guid.CreateVersion7());
      }
    }

    await harness.Bus.Publish(message, messageType, Ct);

    var published = await harness.Published.SelectAsync(_ => true, Ct).FirstAsync(Ct);
    Assert.Equal(id, published.Context.CorrelationId);
  }
}
