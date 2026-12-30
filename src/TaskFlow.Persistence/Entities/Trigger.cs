using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Jobs;

namespace TaskFlow.Persistence.Entities;

internal sealed class TriggerConfiguration : IEntityTypeConfiguration<Trigger>
{
  public void Configure(EntityTypeBuilder<Trigger> builder)
  {
    builder.ToTable("triggers", table =>
    {
      table.HasCheckConstraint("ck_triggers_kind", "kind in ('job', 'run', 'template')");
      table.HasCheckConstraint("ck_triggers_overlap", "overlap in ('skip', 'allow')");
    });

    builder.HasKey(trigger => trigger.Id);
    builder.HasIndex(trigger => trigger.NextFireAt).HasFilter("not paused");

    builder.Property(trigger => trigger.Name).HasMaxLength(JobLimits.NameMaxLength);
    builder.Property(trigger => trigger.Cron).HasMaxLength(100);
    builder.Property(trigger => trigger.TimeZone).HasMaxLength(64);
    builder.Property(trigger => trigger.Overlap).HasMaxLength(8);
    builder.Property(trigger => trigger.Kind).HasMaxLength(8);
    builder.Property(trigger => trigger.Body).HasColumnType("jsonb");
    builder.HasOne<Template>().WithMany().HasForeignKey(trigger => trigger.TemplateId).OnDelete(DeleteBehavior.Restrict);
  }
}

internal sealed class TriggerFireConfiguration : IEntityTypeConfiguration<TriggerFire>
{
  public void Configure(EntityTypeBuilder<TriggerFire> builder)
  {
    builder.ToTable("trigger_fires", table =>
      table.HasCheckConstraint("ck_trigger_fires_outcome", "outcome in ('created', 'skipped_overlap', 'failed')"));

    builder.HasKey(fire => fire.Id);
    builder.HasIndex(fire => new { fire.TriggerId, fire.Id }).IsDescending(false, true);
    builder.HasOne<Trigger>().WithMany().HasForeignKey(fire => fire.TriggerId).OnDelete(DeleteBehavior.Cascade);

    builder.Property(fire => fire.Outcome).HasMaxLength(16);
    builder.Property(fire => fire.Error).HasMaxLength(1000);
  }
}

public sealed class Trigger
{
  public Guid Id { get; set; }
  public string? Name { get; set; }
  public string Cron { get; set; } = null!;
  public string TimeZone { get; set; } = null!;
  public string Overlap { get; set; } = null!;
  public string Kind { get; set; } = null!;
  public string Body { get; set; } = null!;
  public bool Paused { get; set; }
  public DateTimeOffset? NextFireAt { get; set; }
  public Guid? LastJobId { get; set; }
  public Guid? LastRunId { get; set; }
  public Guid? TemplateId { get; set; }
  public DateTimeOffset CreatedAt { get; set; }
  public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TriggerFire
{
  public Guid Id { get; set; }
  public Guid TriggerId { get; set; }
  public DateTimeOffset ScheduledAt { get; set; }
  public DateTimeOffset FiredAt { get; set; }
  public string Outcome { get; set; } = null!;
  public Guid? JobId { get; set; }
  public Guid? RunId { get; set; }
  public int Missed { get; set; }
  public string? Error { get; set; }
}
