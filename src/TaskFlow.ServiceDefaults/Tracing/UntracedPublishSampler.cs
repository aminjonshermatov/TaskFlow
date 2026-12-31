using OpenTelemetry.Trace;

namespace TaskFlow.ServiceDefaults.Tracing;

internal sealed class UntracedPublishSampler : Sampler
{
  private static readonly SamplingResult Drop = new(SamplingDecision.Drop);

  private readonly string[] _sendSpanSuffixes;
  private readonly string[] _queuePrefixes;
  private readonly Sampler _inner;

  public UntracedPublishSampler(IEnumerable<Type> messageTypes, IEnumerable<string> queuePrefixes, Sampler inner)
  {
    _sendSpanSuffixes = [.. messageTypes.Select(SendSpanSuffix).Distinct(StringComparer.Ordinal)];
    _queuePrefixes = [.. queuePrefixes];
    _inner = inner;
    Description = $"{nameof(UntracedPublishSampler)}{{{inner.Description}}}";
  }

  public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
  {
    var name = samplingParameters.Name;
    foreach (var suffix in _sendSpanSuffixes)
    {
      if (name.EndsWith(suffix, StringComparison.Ordinal))
      {
        return Drop;
      }
    }
    foreach (var prefix in _queuePrefixes)
    {
      if (name.StartsWith(prefix, StringComparison.Ordinal))
      {
        return Drop;
      }
    }
    return _inner.ShouldSample(samplingParameters);
  }

  internal static string SendSpanSuffix(Type messageType) => $"{messageType.Namespace}:{messageType.Name} send";
}
