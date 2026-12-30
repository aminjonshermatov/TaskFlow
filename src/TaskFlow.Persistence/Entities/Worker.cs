using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaskFlow.Persistence.Entities;

internal sealed class WorkerConfiguration : IEntityTypeConfiguration<Worker>
{
  public void Configure(EntityTypeBuilder<Worker> builder)
  {
    builder.ToTable("workers");

    builder.HasKey(x => x.Id);
    builder.Property(x => x.Slots).HasDefaultValue(1);
    builder.Property(x => x.RunningJobIds).HasDefaultValueSql("'{}'");
    builder.Property(x => x.DefaultMemoryMiB).HasColumnName("default_memory_mib");
    builder.Property(x => x.MaxMemoryMiB).HasColumnName("max_memory_mib");
  }
}

public sealed class Worker
{
  public string Id { get; set; } = null!;
  public string Host { get; set; } = null!;
  public int Slots { get; set; }
  public Guid[] RunningJobIds { get; set; } = [];
  public int? DefaultMemoryMiB { get; set; }
  public int? MaxMemoryMiB { get; set; }
  public int? DefaultCpuMillis { get; set; }
  public int? MaxCpuMillis { get; set; }
  public DateTimeOffset LastSeenAt { get; set; }
}
