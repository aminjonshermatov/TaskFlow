using System.Collections.Concurrent;

using TaskFlow.Contracts.Logs;
using TaskFlow.Worker.Logs;

namespace TaskFlow.UnitTests.Fixtures;

internal sealed class RecordingLogBatchPublisher : ILogBatchPublisher
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

  private readonly ConcurrentQueue<LogBatch> _batches = new();

  public Func<LogBatch, CancellationToken, Task<bool>>? Behavior { get; set; }

  public Task SendGate { get; set; } = Task.CompletedTask;

  public IReadOnlyList<LogBatch> Batches => [.. _batches];

  public IReadOnlyList<LogLine> Lines => [.. _batches.SelectMany(b => b.Lines)];

  public async ValueTask<Task<bool>> SendAsync(LogBatch batch, CancellationToken ct)
  {
    _batches.Enqueue(batch);
    await SendGate.WaitAsync(ct);
    return Behavior is null ? Task.FromResult(true) : Behavior(batch, ct);
  }

  public async Task WaitUntilAsync(Func<IReadOnlyList<LogBatch>, bool> condition, CancellationToken ct)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(WaitTimeout);
    while (!condition(Batches))
    {
      await Task.Delay(TimeSpan.FromMilliseconds(5), timeout.Token);
    }
  }

  public static Task<bool> HangUntilCanceled(CancellationToken ct)
  {
    var hang = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    ct.Register(() => hang.TrySetResult(false));
    return hang.Task;
  }
}
