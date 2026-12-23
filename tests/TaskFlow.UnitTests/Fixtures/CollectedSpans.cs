using System.Collections.Concurrent;
using System.Diagnostics;

using OpenTelemetry;

namespace TaskFlow.UnitTests.Fixtures;

public sealed class CollectedSpans : BaseExporter<Activity>
{
  private readonly ConcurrentQueue<Activity> _spans = new();

  public IReadOnlyList<Activity> All => [.. _spans];

  public BaseProcessor<Activity> CreateProcessor() => new SimpleActivityExportProcessor(this);

  public override ExportResult Export(in Batch<Activity> batch)
  {
    foreach (var activity in batch)
    {
      _spans.Enqueue(activity);
    }
    return ExportResult.Success;
  }

  private static string Describe(Activity span)
  {
    var exceptions = span.Events
      .Where(e => e.Name == "exception")
      .Select(e => $"{e.Tags.FirstOrDefault(t => t.Key == "exception.type").Value}: {e.Tags.FirstOrDefault(t => t.Key == "exception.message").Value}")
      .ToList();
    return exceptions.Count == 0 ? span.DisplayName : $"{span.DisplayName} [{string.Join("; ", exceptions)}]";
  }

  public async Task<Activity> WaitForAsync(Func<Activity, bool> predicate, TimeSpan timeout, CancellationToken ct)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(timeout);
    while (true)
    {
      if (All.FirstOrDefault(predicate) is { } found)
      {
        return found;
      }
      try
      {
        await Task.Delay(TimeSpan.FromMilliseconds(50), cts.Token);
      }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested)
      {
        throw new TimeoutException($"No matching span within {timeout}. Collected: {string.Join(", ", All.Select(Describe))}");
      }
    }
  }
}
