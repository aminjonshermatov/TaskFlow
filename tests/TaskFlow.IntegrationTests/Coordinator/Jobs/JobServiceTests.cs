using System.Security.Cryptography;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobServiceTests(InfraFixture infra)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static readonly byte[] HashA = SHA256.HashData(Encoding.UTF8.GetBytes("request A"));
  private static readonly byte[] HashB = SHA256.HashData(Encoding.UTF8.GetBytes("request B"));

  private static SubmitJobCommand Command(DateTimeOffset? startAt = null) => new(
    Command: "echo hi",
    StartAt: startAt,
    TimeoutSeconds: 10,
    MaxAttempts: 2,
    RetryOn: RetryOn.Lost | RetryOn.TimedOut,
    BackoffSeconds: 5);

  private static IdempotencyKey Key(string raw)
  {
    Assert.True(IdempotencyKey.TryParse(raw, out var key, out _));
    return key;
  }

  private async Task<IHost> StartHostAsync()
  {
    var host = await infra.BuildHostAsync(services => services.AddScoped<JobService>(), Ct);

    await using var scope = host.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(Ct);
    return host;
  }

  private static async Task<SubmitJobResult> SubmitAsync(
    IHost host, IdempotencyKey? key, byte[] hash, SubmitJobCommand command)
  {
    await using var scope = host.Services.CreateAsyncScope();
    var service = scope.ServiceProvider.GetRequiredService<JobService>();
    return await service.SubmitAsync(key, hash, command, Ct);
  }

  private static async Task<int> CountJobsAsync(IHost host)
  {
    await using var scope = host.Services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs.CountAsync(Ct);
  }

  [Fact]
  public async Task NewJob_IsStoredWithAllFields()
  {
    using var host = await StartHostAsync();
    var key = Key("key-1");

    var result = await SubmitAsync(host, key, HashA, Command());

    var created = Assert.IsType<SubmitJobResult.Created>(result);
    await using var scope = host.Services.CreateAsyncScope();
    var stored = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
      .AsNoTracking()
      .SingleAsync(job => job.CorrelationId == created.Job.CorrelationId, Ct);

    Assert.Equal("scheduled", stored.CurrentState);
    Assert.Equal("echo hi", stored.Command);
    Assert.Equal(10, stored.TimeoutSeconds);
    Assert.Equal(2, stored.MaxAttempts);
    Assert.Equal(RetryOn.Lost | RetryOn.TimedOut, stored.RetryOn);
    Assert.Equal(5, stored.BackoffSeconds);
    Assert.Equal(0, stored.CurrentAttempt);
    Assert.Equal(stored.StartAt, stored.DueAt);
    Assert.Equal("key-1", stored.IdempotencyKey);
    Assert.Equal(HashA, stored.RequestHash);
  }

  [Fact]
  public async Task WithoutKey_SameRequestTwice_CreatesTwoJobs()
  {
    using var host = await StartHostAsync();

    var first = Assert.IsType<SubmitJobResult.Created>(await SubmitAsync(host, null, HashA, Command()));
    var second = Assert.IsType<SubmitJobResult.Created>(await SubmitAsync(host, null, HashA, Command()));

    Assert.NotEqual(first.Job.CorrelationId, second.Job.CorrelationId);
    Assert.Equal(2, await CountJobsAsync(host));
  }

  [Fact]
  public async Task SameKeySameHash_IsReplayedWithSameJob()
  {
    using var host = await StartHostAsync();
    var key = Key("key-replay");

    var created = Assert.IsType<SubmitJobResult.Created>(await SubmitAsync(host, key, HashA, Command()));
    var replayed = Assert.IsType<SubmitJobResult.Replayed>(await SubmitAsync(host, key, HashA, Command()));

    Assert.Equal(created.Job.CorrelationId, replayed.Job.CorrelationId);
    Assert.Equal(1, await CountJobsAsync(host));
  }

  [Fact]
  public async Task SameKeyDifferentHash_IsMismatchAndKeepsOriginal()
  {
    using var host = await StartHostAsync();
    var key = Key("key-mismatch");

    var created = Assert.IsType<SubmitJobResult.Created>(await SubmitAsync(host, key, HashA, Command()));
    Assert.IsType<SubmitJobResult.FingerprintMismatch>(await SubmitAsync(host, key, HashB, Command()));

    await using var scope = host.Services.CreateAsyncScope();
    var stored = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
      .AsNoTracking()
      .SingleAsync(Ct);
    Assert.Equal(created.Job.CorrelationId, stored.CorrelationId);
    Assert.Equal(HashA, stored.RequestHash);
  }

  [Fact]
  public async Task ConcurrentSameKey_CreatesExactlyOneJob()
  {
    const int Requests = 10;
    using var host = await StartHostAsync();
    var key = Key("key-concurrent");

    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var calls = Enumerable.Range(0, Requests)
      .Select(_ => Task.Run(async () =>
      {
        await start.Task;
        return await SubmitAsync(host, key, HashA, Command());
      }, Ct))
      .ToList();
    start.SetResult();
    var results = await Task.WhenAll(calls);

    Assert.Single(results.OfType<SubmitJobResult.Created>());
    Assert.Equal(Requests - 1, results.OfType<SubmitJobResult.Replayed>().Count());
    var ids = results
      .Select(result => result switch
      {
        SubmitJobResult.Created created => created.Job.CorrelationId,
        SubmitJobResult.Replayed replayed => replayed.Job.CorrelationId,
        _ => throw new InvalidOperationException($"Unexpected result: {result}"),
      })
      .Distinct();
    Assert.Single(ids);
    Assert.Equal(1, await CountJobsAsync(host));
  }

  [Fact]
  public async Task StartAtInThePast_IsClampedToCreatedAt()
  {
    using var host = await StartHostAsync();

    var result = await SubmitAsync(host, null, HashA, Command(startAt: DateTimeOffset.UtcNow.AddDays(-1)));

    var created = Assert.IsType<SubmitJobResult.Created>(result);
    Assert.Equal(created.Job.CreatedAt, created.Job.StartAt);
    Assert.Equal(created.Job.CreatedAt, created.Job.DueAt);
  }

  [Fact]
  public async Task StartAtWithNonUtcOffset_IsStoredAsSameInstant()
  {
    using var host = await StartHostAsync();
    var startAt = DateTimeOffset.UtcNow.AddHours(1).ToOffset(TimeSpan.FromHours(3));

    var created = Assert.IsType<SubmitJobResult.Created>(
      await SubmitAsync(host, null, HashA, Command(startAt)));

    await using var scope = host.Services.CreateAsyncScope();
    var stored = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
      .AsNoTracking()
      .SingleAsync(job => job.CorrelationId == created.Job.CorrelationId, Ct);
    Assert.Equal(startAt.UtcDateTime, stored.StartAt.UtcDateTime, TimeSpan.FromMilliseconds(1));
  }
}
