using System.Collections.Concurrent;

using MassTransit;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobCorrelationOutboxTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Messages_published_through_the_bus_outbox_carry_the_job_id_as_correlation_id()
  {
    var observed = new CorrelationIds();
    using var host = await infra.BuildHostAsync(ct: Ct);
    var jobId = Guid.CreateVersion7();
    await QueuedJob.SeedAsync(host.Services, jobId, Ct);
    host.Services.GetRequiredService<IBus>().ConnectConsumeObserver(observed);

    await host.StartAsync(Ct);
    try
    {
      await using (var scope = host.Services.CreateAsyncScope())
      {
        var publish = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        await publish.Publish(new JobDue(jobId), Ct);
        await publish.Publish(new CancelJobRequested(jobId), Ct);
        await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().SaveChangesAsync(Ct);
      }

      Assert.Equal(jobId, await observed.OfAsync<JobDue>());
      Assert.Equal(jobId, await observed.OfAsync<CancelJobRequested>());
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }
}

file sealed class CorrelationIds : IConsumeObserver
{
  private readonly ConcurrentDictionary<Type, TaskCompletionSource<Guid?>> _byType = new();

  public Task<Guid?> OfAsync<T>() => Of(typeof(T)).Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

  public Task PreConsume<T>(ConsumeContext<T> context) where T : class
  {
    Of(typeof(T)).TrySetResult(context.CorrelationId);
    return Task.CompletedTask;
  }

  public Task PostConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;

  public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class => Task.CompletedTask;

  private TaskCompletionSource<Guid?> Of(Type type) =>
    _byType.GetOrAdd(type, _ => new TaskCompletionSource<Guid?>(TaskCreationOptions.RunContinuationsAsynchronously));
}
