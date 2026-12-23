using OpenTelemetry.Trace;

namespace TaskFlow.ServiceDefaults.Tracing;

internal sealed class UntracedPublishSampler : Sampler
{
  private static readonly SamplingResult Drop = new(SamplingDecision.Drop);

  private readonly string[] _sendSpanSuffixes;
  private readonly Sampler _inner;

  public UntracedPublishSampler(IEnumerable<Type> messageTypes, Sampler inner)
  {
    _sendSpanSuffixes = [.. messageTypes.Select(SendSpanSuffix).Distinct(StringComparer.Ordinal)];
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
    return _inner.ShouldSample(samplingParameters);
  }

  internal static string SendSpanSuffix(Type messageType) => $"{messageType.Namespace}:{messageType.Name} send";
}
