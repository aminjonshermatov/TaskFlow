using System.Diagnostics;

using Microsoft.Extensions.Configuration;

using OpenTelemetry.Trace;

using TaskFlow.ServiceDefaults.Tracing;

namespace TaskFlow.UnitTests.ServiceDefaults;

public sealed class RootSamplerTests
{
  [Theory]
  [InlineData(null, null, SamplingDecision.RecordAndSample)]
  [InlineData("always_on", null, SamplingDecision.RecordAndSample)]
  [InlineData("parentbased_always_on", null, SamplingDecision.RecordAndSample)]
  [InlineData("always_off", null, SamplingDecision.Drop)]
  [InlineData(" Parentbased_Always_Off ", null, SamplingDecision.Drop)]
  [InlineData("traceidratio", "0", SamplingDecision.Drop)]
  [InlineData("parentbased_traceidratio", "1", SamplingDecision.RecordAndSample)]
  [InlineData("traceidratio", null, SamplingDecision.RecordAndSample)]
  public void Sampler_FollowsTheEnvironment(string? sampler, string? arg, SamplingDecision expected)
  {
    var root = RootSampler.FromConfiguration(Configuration(sampler, arg));

    var result = root.ShouldSample(new SamplingParameters(
      default, ActivityTraceId.CreateRandom(), "dispatch job", ActivityKind.Internal));

    Assert.Equal(expected, result.Decision);
  }

  [Theory]
  [InlineData("jaeger_remote", null)]
  [InlineData("traceidratio", "1.5")]
  [InlineData("traceidratio", "half")]
  public void UnsupportedSetting_FailsAtStartup(string sampler, string? arg)
  {
    Assert.Throws<InvalidOperationException>(() => RootSampler.FromConfiguration(Configuration(sampler, arg)));
  }

  private static IConfiguration Configuration(string? sampler, string? arg) =>
    new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?>
      {
        [RootSampler.SamplerKey] = sampler,
        [RootSampler.SamplerArgKey] = arg,
      })
      .Build();
}
