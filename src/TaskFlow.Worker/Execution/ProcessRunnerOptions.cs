using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Worker.Execution;

internal sealed class ProcessRunnerOptions
{
  public const string SectionName = "ProcessRunner";

  [Required]
  public string WorkRoot { get; set; } = Path.Combine(Path.GetTempPath(), "taskflow", "jobs");

  public string? CgroupRoot { get; set; }

  [Required]
  public string Shell { get; set; } = "/bin/bash";

  [Required]
  public string Wrapper { get; set; } = "/bin/sh";

  [Required]
  public string Bwrap { get; set; } = "/usr/bin/bwrap";

  [Required]
  public string Nsenter { get; set; } = "/usr/bin/nsenter";

  [Required]
  public string Setpriv { get; set; } = "/usr/bin/setpriv";

  [Required]
  public string Setsid { get; set; } = "/usr/bin/setsid";

  public string[] SandboxHiddenPaths { get; set; } = ["/var/run/secrets"];

  [Required]
  public string JobPath { get; set; } = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin";

  [Range(typeof(TimeSpan), "00:00:00", "00:05:00", ErrorMessage = "KillGrace must be in [0s, 5m]")]
  public TimeSpan KillGrace { get; set; } = TimeSpan.FromSeconds(10);

  [Range(typeof(TimeSpan), "00:00:01", "00:01:00", ErrorMessage = "CgroupDrainTimeout must be in [1s, 1m]")]
  public TimeSpan CgroupDrainTimeout { get; set; } = TimeSpan.FromSeconds(5);

  [Range(256, 1024 * 1024, ErrorMessage = "MaxLineBytes must be in [256, 1 MiB]")]
  public int MaxLineBytes { get; set; } = 8 * 1024;
}
