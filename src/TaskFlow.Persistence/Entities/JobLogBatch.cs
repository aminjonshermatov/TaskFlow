using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaskFlow.Persistence.Entities;

internal sealed class JobLogBatchConfiguration : IEntityTypeConfiguration<JobLogBatch>
{
  public void Configure(EntityTypeBuilder<JobLogBatch> builder)
  {
    builder.ToTable("job_log_batches");

    builder.HasKey(x => new { x.JobId, x.Attempt, x.FirstSeq });
    builder.Property(x => x.Lines).HasColumnType("jsonb").UseCompressionMethod("lz4");
    builder.HasIndex(x => x.ArchivedAt);
  }
}

public sealed class JobLogBatch
{
  public Guid JobId { get; set; }
  public int Attempt { get; set; }
  public long FirstSeq { get; set; }
  public int LineCount { get; set; }
  public bool IsLast { get; set; }
  public string Lines { get; set; } = null!;
  public long StreamOffset { get; set; }
  public DateTimeOffset ArchivedAt { get; set; }
}
