using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Resources;

namespace TaskFlow.Persistence.Entities;

internal sealed class JobInputConfiguration : IEntityTypeConfiguration<JobInput>
{
  public void Configure(EntityTypeBuilder<JobInput> builder)
  {
    builder.ToTable("job_inputs");

    builder.HasKey(input => new { input.JobId, input.Ordinal });
    builder.HasIndex(input => input.ResourceId);
    builder.HasOne<JobState>().WithMany(job => job.Inputs).HasForeignKey(input => input.JobId).OnDelete(DeleteBehavior.Cascade);

    builder.Property(input => input.Path).HasMaxLength(ResourceLimits.PathMaxLength);
    builder.Property(input => input.ParentKey).HasMaxLength(64);
    builder.Property(input => input.OutputName).HasMaxLength(ResourceLimits.OutputNameMaxLength);
    builder.Property(input => input.ParentStatus).HasMaxLength(32);
  }
}

public sealed class JobInput
{
  public Guid JobId { get; set; }
  public int Ordinal { get; set; }
  public Guid? ResourceId { get; set; }
  public string Path { get; set; } = null!;
  public string? ParentKey { get; set; }
  public string? OutputName { get; set; }
  public string? ParentStatus { get; set; }
}

public sealed class JobOutput
{
  public string Name { get; set; } = null!;
  public string Path { get; set; } = null!;
}
