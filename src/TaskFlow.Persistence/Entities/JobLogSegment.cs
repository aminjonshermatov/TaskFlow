using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaskFlow.Persistence.Entities;

internal sealed class JobLogSegmentConfiguration : IEntityTypeConfiguration<JobLogSegment>
{
  public void Configure(EntityTypeBuilder<JobLogSegment> builder)
  {
    builder.ToTable("job_log_segments");

    builder.HasKey(x => new { x.JobId, x.Attempt, x.FirstSeq });
    builder.Property(x => x.Blocks).HasColumnType("jsonb");
    builder.HasIndex(x => x.ArchivedAt);
  }
}

public sealed class JobLogSegment
{
  public Guid JobId { get; set; }
  public int Attempt { get; set; }
  public long FirstSeq { get; set; }
  public long EndSeq { get; set; }
  public bool IsLast { get; set; }
  public long StreamOffset { get; set; }
  public DateTimeOffset ArchivedAt { get; set; }
  public long Size { get; set; }
  public string Blocks { get; set; } = null!;
}
