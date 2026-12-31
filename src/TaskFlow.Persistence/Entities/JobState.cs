using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;

namespace TaskFlow.Persistence.Entities;

internal sealed class JobStateConfiguration : IEntityTypeConfiguration<JobState>
{
  public void Configure(EntityTypeBuilder<JobState> builder)
  {
    // start_at is clamped to the creation time on submit (spec §7): a job never starts "in the past".
    builder.ToTable("jobs", table => table.HasCheckConstraint(
        "ck_jobs_start_at_not_before_created_at",
        "start_at >= created_at"));

    builder.HasKey(jobState => jobState.CorrelationId);
    builder.HasIndex(jobState => jobState.DueAt).HasFilter("due_at is not null");
    builder.HasIndex(jobState => jobState.IdempotencyKey).IsUnique().HasFilter("idempotency_key is not null");
    builder.HasIndex(jobState => new { jobState.CurrentState, jobState.CorrelationId }).IsDescending(false, true);

    builder.Property(jobState => jobState.Name).HasMaxLength(JobLimits.NameMaxLength);
    builder.Property(jobState => jobState.Description).HasMaxLength(JobLimits.DescriptionMaxLength);
    builder.Property(jobState => jobState.Tags).HasDefaultValueSql("'{}'::text[]");
    builder.HasIndex(jobState => jobState.Tags).HasMethod("gin");
    builder.HasIndex(jobState => jobState.Name).HasMethod("gin").HasOperators("gin_trgm_ops");
    builder.HasIndex(jobState => jobState.Command).HasMethod("gin").HasOperators("gin_trgm_ops");

    builder.HasOne<RunState>().WithMany().HasForeignKey(jobState => jobState.RunId);
    builder.HasOne<Trigger>().WithMany().HasForeignKey(jobState => jobState.TriggerId).OnDelete(DeleteBehavior.SetNull);
    builder.HasIndex(jobState => new { jobState.RunId, jobState.TaskKey }).IsUnique().HasFilter("run_id is not null");
    builder.HasIndex(jobState => jobState.CorrelationId).IsDescending().HasFilter("run_id is null").HasDatabaseName("ix_jobs_standalone");
    builder.Property(jobState => jobState.TaskKey).HasMaxLength(RunLimits.TaskKeyMaxLength);
    builder.OwnsMany(jobState => jobState.Outputs, outputs => outputs.ToJson("outputs"));
    builder.Property(jobState => jobState.Params).AsParamValues();
    builder.Property(jobState => jobState.Priority).HasDefaultValue(JobPriority.Normal).HasSentinel(default);
    builder.Property(jobState => jobState.MemoryMiB).HasColumnName("memory_mib");
  }
}

public sealed class JobState : SagaStateMachineInstance
{
  public Guid CorrelationId { get; set; }
  public string CurrentState { get; set; } = null!;

  public string Command { get; set; } = null!;
  public string? Name { get; set; }
  public string? Description { get; set; }
  public string[] Tags { get; set; } = [];
  public DateTimeOffset StartAt { get; set; }
  public int TimeoutSeconds { get; set; }
  public int? MemoryMiB { get; set; }
  public int? CpuMillis { get; set; }
  public int? HoldMinutes { get; set; }
  public JobPriority Priority { get; set; } = JobPriority.Normal;
  public int MaxAttempts { get; set; } = 1;
  public RetryOn RetryOn { get; set; } = RetryOn.Lost;
  public int BackoffSeconds { get; set; }

  public int CurrentAttempt { get; set; }
  public int AttemptLimit { get; set; }
  public int Reopens { get; set; }
  public DateTimeOffset? DueAt { get; set; }
  public DateTimeOffset? CancelRequestedAt { get; set; }

  public string? IdempotencyKey { get; set; }
  public byte[]? RequestHash { get; set; }
  public string? TraceParent { get; set; }

  public Guid? RunId { get; set; }
  public Guid? TriggerId { get; set; }
  public Dictionary<string, string> Params { get; set; } = [];
  public string? TaskKey { get; set; }
  public TriggerRule? TriggerRule { get; set; }

  public DateTimeOffset CreatedAt { get; set; }
  public DateTimeOffset? FinishedAt { get; set; }
  public DateTimeOffset UpdatedAt { get; set; }

  public List<JobAttempt> Attempts { get; set; } = [];
  public List<JobInput> Inputs { get; set; } = [];
  public List<JobOutput> Outputs { get; set; } = [];
}
