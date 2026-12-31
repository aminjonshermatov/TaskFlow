using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Persistence.Entities;

internal sealed class JobAttemptConfiguration : IEntityTypeConfiguration<JobAttempt>
{
  public void Configure(EntityTypeBuilder<JobAttempt> builder)
  {
    builder.ToTable("job_attempts");

    builder.HasKey(jobAttempt => new { jobAttempt.JobId, jobAttempt.Attempt });
    builder.HasOne<JobState>().WithMany(job => job.Attempts).HasForeignKey(attempt => attempt.JobId);
    builder.Property(jobAttempt => jobAttempt.MemoryMiB).HasColumnName("memory_mib");
  }
}

public sealed class JobAttempt
{
  public Guid JobId { get; set; }
  public int Attempt { get; set; }
  public string? WorkerId { get; set; }

  public int? MemoryMiB { get; set; }
  public int? CpuMillis { get; set; }

  public JobResult? Result { get; set; }
  public int? ExitCode { get; set; }
  public string? Error { get; set; }

  public DateTimeOffset? StartedAt { get; set; }
  public DateTimeOffset? FinishedAt { get; set; }
  public DateTimeOffset? TerminalOpenedAt { get; set; }

  public DateTimeOffset? PausedAt { get; set; }
  public DateTimeOffset? PausedUntil { get; set; }
  public int PausedSeconds { get; set; }
  public int PauseRevision { get; set; }

  public DateTimeOffset? SandboxHeldUntil { get; set; }
  public DateTimeOffset? SandboxReleasedAt { get; set; }
  public bool SandboxHoldRefused { get; set; }

  public bool IsSandboxHeld(DateTimeOffset now) => SandboxReleasedAt is null && SandboxHeldUntil > now;
}
