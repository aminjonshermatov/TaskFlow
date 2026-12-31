using System.Diagnostics;

using MassTransit.Logging;

using OpenTelemetry;
using OpenTelemetry.Trace;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Tracing;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.IntegrationTests.Terminals;

internal sealed class TerminalSpans : IDisposable
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

  private static readonly string[] SessionMessages =
  [
    nameof(TerminalReady), nameof(TerminalInput), nameof(TerminalOutput), nameof(TerminalResize),
    nameof(TerminalAck), nameof(TerminalKeepAlive), nameof(TerminalClosed),
  ];

  private readonly CollectedSpans _spans = new();
  private readonly TracerProvider _provider;

  public TerminalSpans()
  {
    _provider = Sdk.CreateTracerProviderBuilder()
      .AddSource(DiagnosticHeaders.DefaultListenerName)
      .AddSource("Microsoft.AspNetCore")
      .SetSampler(new ParentBasedSampler(new UntracedPublishSampler([], [TerminalQueues.Prefix], new AlwaysOnSampler())))
      .AddProcessor(_spans.CreateProcessor())
      .Build();
  }

  public string OfSessionMessages => string.Join('\n', _spans.All
    .Where(IsOfSessionMessage)
    .Select(span => $"{span.DisplayName} {string.Join(' ', span.TagObjects)}"));

  public Task<Activity> SentAsync<T>(CancellationToken ct) =>
    _spans.WaitForAsync(span => span.DisplayName.EndsWith($":{typeof(T).Name} send", StringComparison.Ordinal), WaitTimeout, ct);

  public void Dispose() => _provider.Dispose();

  private static bool IsOfSessionMessage(Activity span) =>
    span.TagObjects.Any(tag => tag.Value is string value
      && SessionMessages.Any(name => value.Contains($":{name}", StringComparison.Ordinal)));
}
