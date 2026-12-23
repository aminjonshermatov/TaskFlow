using System.Globalization;

using Microsoft.Extensions.Configuration;

using OpenTelemetry.Trace;

namespace TaskFlow.ServiceDefaults.Tracing;

internal static class RootSampler
{
  public const string SamplerKey = "OTEL_TRACES_SAMPLER";
  public const string SamplerArgKey = "OTEL_TRACES_SAMPLER_ARG";

  public static Sampler FromConfiguration(IConfiguration configuration) =>
    configuration[SamplerKey]?.Trim().ToLowerInvariant() switch
    {
      null or "" or "always_on" or "parentbased_always_on" => new AlwaysOnSampler(),
      "always_off" or "parentbased_always_off" => new AlwaysOffSampler(),
      "traceidratio" or "parentbased_traceidratio" => new TraceIdRatioBasedSampler(Ratio(configuration[SamplerArgKey])),
      var other => throw new InvalidOperationException(
        $"{SamplerKey}='{other}' is not supported. Use always_on, always_off or traceidratio (parentbased_ variants are the same: parents are always respected)."),
    };

  private static double Ratio(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return 1.0;
    }
    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio) && ratio is >= 0 and <= 1)
    {
      return ratio;
    }
    throw new InvalidOperationException($"{SamplerArgKey}='{value}' must be a number from 0 to 1.");
  }
}
