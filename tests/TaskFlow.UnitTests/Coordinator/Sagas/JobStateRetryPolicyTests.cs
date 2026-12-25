using MassTransit;
using MassTransit.Testing;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using TaskFlow.Coordinator.Sagas;
using TaskFlow.Persistence;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateRetryPolicyTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<string, bool> Cases => new()
  {
    { "npgsql-execution-strategy-wrapper-40001", true },
    { "npgsql-execution-strategy-wrapper-40P01", true },
    { "postgres-40001", true },
    { "db-update-with-transient-inner", true },
    { "db-update-inbox-unique-violation", true },
    { "db-update-other-unique-violation", false },
    { "postgres-foreign-key-violation", false },
    { "invalid-operation-without-inner", false },
  };

  private static Exception Create(string name) => name switch
  {
    "npgsql-execution-strategy-wrapper-40001" => Wrapped(Postgres(PostgresErrorCodes.SerializationFailure)),
    "npgsql-execution-strategy-wrapper-40P01" => Wrapped(Postgres(PostgresErrorCodes.DeadlockDetected)),
    "postgres-40001" => Postgres(PostgresErrorCodes.SerializationFailure),
    "db-update-with-transient-inner" => new DbUpdateException("save failed", Postgres(PostgresErrorCodes.SerializationFailure)),
    "db-update-inbox-unique-violation" => new DbUpdateException(
      "save failed", Postgres(PostgresErrorCodes.UniqueViolation, PostgresConstants.InboxStateUniqueConstraint)),
    "db-update-other-unique-violation" => new DbUpdateException(
      "save failed", Postgres(PostgresErrorCodes.UniqueViolation, "ix_jobs_idempotency_key")),
    "postgres-foreign-key-violation" => Postgres(PostgresErrorCodes.ForeignKeyViolation),
    "invalid-operation-without-inner" => new InvalidOperationException("bug"),
    _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
  };

  private static InvalidOperationException Wrapped(Exception inner) =>
    new("An exception has been raised that is likely due to a transient failure.", inner);

  private static PostgresException Postgres(string sqlState, string? constraintName = null) =>
    new("simulated", "ERROR", "ERROR", sqlState, constraintName: constraintName);

  [Theory]
  [MemberData(nameof(Cases))]
  public async Task Retries_exactly_the_transient_failures_of_the_saga(string failure, bool retried)
  {
    var script = new FailOnce(Create(failure));
    await using var provider = new ServiceCollection()
      .AddSingleton(script)
      .AddMassTransitTestHarness(cfg =>
      {
        cfg.DisableUsageTelemetry();
        cfg.AddConsumer<FailOnceConsumer>(c => c.UseMessageRetry(JobStateRetryPolicy.Configure));
      })
      .BuildServiceProvider(validateScopes: true);
    var harness = await provider.StartTestHarness();

    await harness.Bus.Publish(new Probe(Guid.CreateVersion7()), Ct);

    var consumed = harness.GetConsumerHarness<FailOnceConsumer>().Consumed;
    Assert.True(await consumed.Any<Probe>(Ct));
    if (retried)
    {
      Assert.False(await harness.Published.Any<Fault<Probe>>(Ct));
      Assert.Equal(2, script.Attempts);
    }
    else
    {
      Assert.True(await harness.Published.Any<Fault<Probe>>(Ct));
      Assert.Equal(1, script.Attempts);
    }
  }

  public sealed record Probe(Guid Id);

  private sealed class FailOnce(Exception failure)
  {
    private int _attempts;

    public int Attempts => Volatile.Read(ref _attempts);

    public void Run()
    {
      if (Interlocked.Increment(ref _attempts) == 1)
      {
        throw failure;
      }
    }
  }

  private sealed class FailOnceConsumer(FailOnce script) : IConsumer<Probe>
  {
    public Task Consume(ConsumeContext<Probe> context)
    {
      script.Run();
      return Task.CompletedTask;
    }
  }
}
