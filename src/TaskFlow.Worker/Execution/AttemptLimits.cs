using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Workers;

namespace TaskFlow.Worker.Execution;

internal sealed record AttemptLimits(int MemoryMiB, int CpuMillis);

internal sealed class AttemptLimitsOptions
{
  public const string SectionName = "Limits";

  [Range(JobLimits.MemoryMiBMin, JobLimits.MemoryMiBMax)]
  public int DefaultMemoryMiB { get; set; } = 1024;

  [Range(JobLimits.MemoryMiBMin, JobLimits.MemoryMiBMax)]
  public int MaxMemoryMiB { get; set; } = 8192;

  [Range(JobLimits.CpuMillisMin, JobLimits.CpuMillisMax)]
  public int DefaultCpuMillis { get; set; } = 1000;

  [Range(JobLimits.CpuMillisMin, JobLimits.CpuMillisMax)]
  public int MaxCpuMillis { get; set; } = 4000;

  public bool DefaultsFit => DefaultMemoryMiB <= MaxMemoryMiB && DefaultCpuMillis <= MaxCpuMillis;

  public AttemptLimits For(RunJob job) => new(job.MemoryMiB ?? DefaultMemoryMiB, job.CpuMillis ?? DefaultCpuMillis);

  public WorkerLimits ToWorkerLimits() => new(DefaultMemoryMiB, MaxMemoryMiB, DefaultCpuMillis, MaxCpuMillis);

  public string? ProblemOf(AttemptLimits limits)
  {
    List<string> problems = [];
    if (limits.MemoryMiB > MaxMemoryMiB)
    {
      problems.Add($"The job asks for {limits.MemoryMiB} MiB of memory, but this worker allows at most {MaxMemoryMiB} MiB.");
    }
    if (limits.CpuMillis > MaxCpuMillis)
    {
      problems.Add($"The job asks for {limits.CpuMillis} CPU millicores, but this worker allows at most {MaxCpuMillis}.");
    }
    return problems.Count == 0 ? null : string.Join(' ', problems);
  }
}

[OptionsValidator]
internal sealed partial class ValidateAttemptLimitsOptions : IValidateOptions<AttemptLimitsOptions>
{
}
