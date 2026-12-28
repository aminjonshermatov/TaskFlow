using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Resources;

namespace TaskFlow.Persistence.Entities;

internal sealed class ResourceConfiguration : IEntityTypeConfiguration<Resource>
{
  public void Configure(EntityTypeBuilder<Resource> builder)
  {
    builder.ToTable("resources", table =>
    {
      table.HasCheckConstraint(
        "ck_resources_created_by",
        "(created_by_kind = 'user' and created_by_job_id is null and created_by_attempt is null and output_name is null)"
        + " or (created_by_kind = 'job' and created_by_job_id is not null and created_by_attempt is not null and output_name is not null)");
      table.HasCheckConstraint("ck_resources_status", "status in ('pending', 'ready', 'failed')");
      table.HasCheckConstraint("ck_resources_kind", "kind in ('file', 'directory')");
    });

    builder.HasKey(resource => resource.Id);
    builder.HasIndex(resource => new { resource.CreatedByJobId, resource.CreatedByAttempt, resource.OutputName })
      .IsUnique()
      .HasFilter("created_by_kind = 'job'")
      .HasDatabaseName("ix_resources_job_output");
    builder.HasIndex(resource => resource.ExpiresAt);

    builder.Property(resource => resource.Name).HasMaxLength(ResourceLimits.NameMaxLength);
    builder.Property(resource => resource.Kind).HasMaxLength(16);
    builder.Property(resource => resource.Status).HasMaxLength(16);
    builder.Property(resource => resource.CreatedByKind).HasMaxLength(16);
    builder.Property(resource => resource.OutputName).HasMaxLength(64);
    builder.Property(resource => resource.Sha256).HasMaxLength(64);
  }
}

public sealed class Resource
{
  public Guid Id { get; set; }
  public string Name { get; set; } = null!;
  public string Kind { get; set; } = null!;
  public string Status { get; set; } = null!;
  public long? Size { get; set; }
  public string? Sha256 { get; set; }

  public string CreatedByKind { get; set; } = null!;
  public Guid? CreatedByJobId { get; set; }
  public int? CreatedByAttempt { get; set; }
  public string? OutputName { get; set; }

  public DateTimeOffset CreatedAt { get; set; }
  public DateTimeOffset ExpiresAt { get; set; }
}
