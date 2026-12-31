using MassTransit;
using MassTransit.Testing;

using TaskFlow.Contracts.Terminals;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence.Entities;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.UnitTests.Coordinator.Sagas;

public sealed class JobStateMachineTerminalTests
{
  private static readonly DateTimeOffset OpenedAt = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<string> AllStatuses => [.. JobStatus.All];

  [Theory]
  [MemberData(nameof(AllStatuses))]
  public async Task Opened_terminal_marks_its_attempt_in_any_status_and_the_first_one_wins(string status)
  {
    await using var harness = await JobStateMachineHarness.StartAsync();
    var jobId = Guid.CreateVersion7();
    harness.Seed(jobId, job =>
    {
      job.CurrentState = status;
      job.Command = "sleep 600";
      job.CurrentAttempt = 2;
      job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = 1 });
      job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = 2 });
    });

    await OpenedAsync(harness, new AttemptTerminalOpened(jobId, 1, OpenedAt));
    await OpenedAsync(harness, new AttemptTerminalOpened(jobId, 1, OpenedAt.AddMinutes(1)));
    await OpenedAsync(harness, new AttemptTerminalOpened(jobId, 3, OpenedAt));

    var saga = harness.Saga.Sagas.Contains(jobId)!;
    Assert.Equal(status, saga.CurrentState);
    Assert.Equal([OpenedAt, null], saga.Attempts.OrderBy(attempt => attempt.Attempt).Select(attempt => attempt.TerminalOpenedAt));
  }

  private static async Task OpenedAsync(JobStateMachineHarness harness, AttemptTerminalOpened message)
  {
    var messageId = NewId.NextGuid();
    await harness.Harness.Bus.Publish(message, context => context.MessageId = messageId, Ct);
    Assert.True(await harness.Harness.Consumed.Any<AttemptTerminalOpened>(received => received.Context.MessageId == messageId, Ct));
    Assert.Null(harness.Harness.Consumed.Select<AttemptTerminalOpened>(received => received.Context.MessageId == messageId, Ct).First().Exception);
  }
}
