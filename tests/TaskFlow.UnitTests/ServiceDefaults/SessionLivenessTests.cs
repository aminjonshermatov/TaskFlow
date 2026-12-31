using Microsoft.Extensions.Time.Testing;

using TaskFlow.ServiceDefaults.Messaging;

namespace TaskFlow.UnitTests.ServiceDefaults;

public sealed class SessionLivenessTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Silence_IsCountedFromTheLastMessage()
  {
    var time = new FakeTimeProvider();
    var liveness = new SessionLiveness(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), time);
    var silent = liveness.WaitForSilenceAsync(Ct);

    time.Advance(TimeSpan.FromSeconds(29));
    liveness.Heard();
    time.Advance(TimeSpan.FromSeconds(29));
    await Task.Yield();
    Assert.False(silent.IsCompleted);

    while (!silent.IsCompleted)
    {
      time.Advance(TimeSpan.FromSeconds(1));
      await Task.Delay(1, Ct);
    }
    await silent;
  }

  [Fact]
  public async Task FailedKeepAlive_DoesNotStopTheNextOnes()
  {
    var time = new FakeTimeProvider();
    var liveness = new SessionLiveness(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), time);
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    var sent = 0;
    var sending = liveness.SendKeepAlivesAsync(_ => ++sent == 1 ? throw new IOException("no broker") : Task.CompletedTask, stop.Token);

    while (sent < 3)
    {
      time.Advance(TimeSpan.FromSeconds(10));
      await Task.Delay(1, Ct);
    }
    await stop.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
  }
}
