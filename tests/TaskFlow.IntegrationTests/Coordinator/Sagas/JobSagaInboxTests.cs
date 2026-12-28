using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using MassTransit.Internals;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Sagas;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobSagaInboxTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task JobDue_DeliveredTwiceWithSameMessageId_IsConsumedOnce()
  {
    var jobId = Guid.CreateVersion7();
    var messageId = Guid.CreateVersion7();

    using var host = await infra.BuildHostAsync(ct: Ct);
    await SeedScheduledJobAsync(host.Services, jobId, Ct);

    var bus = host.Services.GetRequiredService<IBus>();
    var firstReceived = new ReceiveCounter(messageId, expected: 1);
    var bothReceived = new ReceiveCounter(messageId, expected: 2);
    using var firstHandle = bus.ConnectReceiveObserver(firstReceived);
    using var bothHandle = bus.ConnectReceiveObserver(bothReceived);

    await host.StartAsync(Ct);
    var busControl = host.Services.GetRequiredService<IBusControl>();
    Assert.Equal(BusHealthStatus.Healthy, await busControl.WaitForHealthStatus(BusHealthStatus.Healthy, TimeSpan.FromSeconds(10)).OrCanceled(Ct));
    try
    {
      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = messageId, Ct);
      await firstReceived.Done.WaitAsync(TimeSpan.FromSeconds(30), Ct);

      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = messageId, Ct);
      await bothReceived.Done.WaitAsync(TimeSpan.FromSeconds(30), Ct);

      await AssertConsumedOnceAsync(host.Services, jobId, messageId, Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task JobDue_DuplicatesDeliveredConcurrently_IsConsumedOnce()
  {
    var jobId = Guid.CreateVersion7();
    var messageId = Guid.CreateVersion7();

    using var host = await infra.BuildHostAsync(ct: Ct);
    await SeedScheduledJobAsync(host.Services, jobId, Ct);

    var bus = host.Services.GetRequiredService<IBus>();
    var bothReceived = new ReceiveCounter(messageId, expected: 2);
    using var bothHandle = bus.ConnectReceiveObserver(bothReceived);

    await host.StartAsync(Ct);
    var busControl = host.Services.GetRequiredService<IBusControl>();
    Assert.Equal(BusHealthStatus.Healthy, await busControl.WaitForHealthStatus(BusHealthStatus.Healthy, TimeSpan.FromSeconds(10)).OrCanceled(Ct));
    try
    {
      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = messageId, Ct);
      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = messageId, Ct);
      await bothReceived.Done.WaitAsync(TimeSpan.FromSeconds(30), Ct);

      await AssertConsumedOnceAsync(host.Services, jobId, messageId, Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task JobDue_DuplicatesAreConsumedOnce_EvenWhenTheQueueHoldsLeftoverEvents()
  {
    var jobId = Guid.CreateVersion7();
    var messageId = Guid.CreateVersion7();

    using var host = await infra.BuildHostAsync(ct: Ct);
    await SeedScheduledJobAsync(host.Services, jobId, Ct);

    var vhost = InfraFixture.VHostOf(host);
    using (var earlier = await infra.BuildHostAsync(new Dictionary<string, string?> { ["RabbitMq:VHost"] = vhost }, null, Ct))
    {
      await earlier.StartAsync(Ct);
      await earlier.StopAsync(CancellationToken.None);
    }

    var leftovers = WorkerInfra.CreateBus(infra, vhost);
    await leftovers.StartAsync(Ct);
    await leftovers.Publish(new JobStarted(Guid.CreateVersion7(), 1, "worker", TimeProvider.System.GetUtcNow()), Ct);
    await leftovers.Publish(new JobStarted(Guid.CreateVersion7(), 1, "worker", TimeProvider.System.GetUtcNow()), Ct);
    await leftovers.StopAsync(CancellationToken.None);

    var bus = host.Services.GetRequiredService<IBus>();
    var bothReceived = new ReceiveCounter(messageId, expected: 2);
    using var bothHandle = bus.ConnectReceiveObserver(bothReceived);

    await host.StartAsync(Ct);
    try
    {
      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = messageId, Ct);
      await bus.Publish(new JobDue(jobId), ctx => ctx.MessageId = messageId, Ct);
      await bothReceived.Done.WaitAsync(TimeSpan.FromSeconds(30), Ct);

      await AssertConsumedOnceAsync(host.Services, jobId, messageId, Ct);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private static async Task AssertConsumedOnceAsync(
    IServiceProvider services, Guid jobId, Guid messageId, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

    var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.CorrelationId == jobId, ct);
    Assert.Equal(JobStatus.Queued, job.CurrentState);
    Assert.Equal(1, job.CurrentAttempt);

    var inbox = Assert.Single(await db.Set<InboxState>()
      .AsNoTracking()
      .Where(i => i.MessageId == messageId)
      .ToListAsync(ct));
    Assert.NotNull(inbox.Consumed);
  }

  private static async Task SeedScheduledJobAsync(IServiceProvider services, Guid jobId, CancellationToken ct)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    await db.Database.MigrateAsync(ct);

    var now = TimeProvider.System.GetUtcNow();
    db.Jobs.Add(new JobState
    {
      CorrelationId = jobId,
      CurrentState = JobStatus.Scheduled,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      DueAt = now,
      CreatedAt = now,
      UpdatedAt = now,
    });
    await db.SaveChangesAsync(ct);
  }
}

file sealed class ReceiveCounter(Guid messageId, int expected) : IReceiveObserver
{
  private int _count;
  private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

  public Task Done => _done.Task;

  public Task PostReceive(ReceiveContext context)
  {
    if (context.GetMessageId() != messageId)
    {
      return Task.CompletedTask;
    }

    if (Interlocked.Increment(ref _count) == expected)
    {
      _done.TrySetResult();
    }
    return Task.CompletedTask;
  }

  public Task ReceiveFault(ReceiveContext context, Exception exception)
  {
    if (context.GetMessageId() != messageId)
    {
      return Task.CompletedTask;
    }

    _done.TrySetException(exception);
    return Task.CompletedTask;
  }

  public Task PreReceive(ReceiveContext context) => Task.CompletedTask;

  public Task PostConsume<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType)
    where T : class => Task.CompletedTask;

  public Task ConsumeFault<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType, Exception exception)
    where T : class => Task.CompletedTask;
}
