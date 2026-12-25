using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaskFlow.Persistence.Entities;

internal sealed class JobEdgeConfiguration : IEntityTypeConfiguration<JobEdge>
{
  public void Configure(EntityTypeBuilder<JobEdge> builder)
  {
    builder.ToTable("job_edges", table => table.HasCheckConstraint("ck_job_edges_not_a_loop", "parent_id <> child_id"));

    builder.HasKey(edge => new { edge.ParentId, edge.ChildId });
    builder.HasIndex(edge => edge.RunId);
    builder.HasIndex(edge => edge.ChildId);
    builder.HasOne<RunState>().WithMany(run => run.Edges).HasForeignKey(edge => edge.RunId);
    builder.HasOne<JobState>().WithMany().HasForeignKey(edge => edge.ParentId).OnDelete(DeleteBehavior.Restrict);
    builder.HasOne<JobState>().WithMany().HasForeignKey(edge => edge.ChildId).OnDelete(DeleteBehavior.Restrict);
  }
}

public sealed class JobEdge
{
  public Guid RunId { get; set; }
  public Guid ParentId { get; set; }
  public Guid ChildId { get; set; }
}
