using System.ComponentModel.DataAnnotations;

using TaskFlow.Worker.Execution;

namespace TaskFlow.Worker.Hosting;

internal sealed class WorkerShutdownOptions
{
  public const string SectionName = "WorkerShutdown";

  public static readonly TimeSpan FinishReserve = TimeSpan.FromSeconds(5);

  [Range(typeof(TimeSpan), "00:00:01", "00:10:00", ErrorMessage = "ShutdownJobWait must be in [1s, 10m]")]
  public TimeSpan ShutdownJobWait { get; set; } = TimeSpan.FromSeconds(25);

  [Range(typeof(TimeSpan), "00:00:01", "00:30:00", ErrorMessage = "HostShutdownTimeout must be in [1s, 30m]")]
  public TimeSpan HostShutdownTimeout { get; set; } = TimeSpan.FromSeconds(50);

  public TimeSpan StopBudget(ProcessRunnerOptions runner) =>
    ShutdownJobWait + runner.KillGrace + runner.CgroupDrainTimeout + FinishReserve;
}
