using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Persistence.Entities;

internal sealed class RunStateConfiguration : IEntityTypeConfiguration<RunState>
{
  public void Configure(EntityTypeBuilder<RunState> builder)
  {
    builder.ToTable("runs");

    builder.HasKey(run => run.CorrelationId);
    builder.HasIndex(run => run.IdempotencyKey).IsUnique().HasFilter("idempotency_key is not null");
    builder.HasIndex(run => new { run.CurrentState, run.CorrelationId }).IsDescending(false, true);

    builder.Property(run => run.Name).HasMaxLength(JobLimits.NameMaxLength);
    builder.HasOne<Trigger>().WithMany().HasForeignKey(run => run.TriggerId).OnDelete(DeleteBehavior.SetNull);
    builder.HasIndex(run => new { run.TemplateId, run.CorrelationId }).IsDescending(false, true).HasFilter("template_id is not null");
    builder.Property(run => run.Priority).HasDefaultValue(JobPriority.Normal).HasSentinel(default);
    builder.Property(run => run.Params).AsParamValues();
  }
}

public sealed class RunState : SagaStateMachineInstance
{
  public Guid CorrelationId { get; set; }
  public string CurrentState { get; set; } = null!;

  public string? Name { get; set; }
  public JobPriority Priority { get; set; } = JobPriority.Normal;

  public string? IdempotencyKey { get; set; }
  public byte[]? RequestHash { get; set; }
  public string? TraceParent { get; set; }
  public Guid? TriggerId { get; set; }
  public Guid? TemplateId { get; set; }
  public int? TemplateVersion { get; set; }
  public Dictionary<string, string> Params { get; set; } = [];

  public DateTimeOffset? CancelRequestedAt { get; set; }
  public DateTimeOffset CreatedAt { get; set; }
  public DateTimeOffset? FinishedAt { get; set; }
  public DateTimeOffset UpdatedAt { get; set; }

  public List<RunTask> Tasks { get; set; } = [];
  public List<JobEdge> Edges { get; set; } = [];
  public List<RunTaskOutput> TaskOutputs { get; set; } = [];
}
