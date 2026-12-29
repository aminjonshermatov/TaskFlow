using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Resources;

namespace TaskFlow.Persistence.Entities;

internal sealed class RunTaskOutputConfiguration : IEntityTypeConfiguration<RunTaskOutput>
{
  public void Configure(EntityTypeBuilder<RunTaskOutput> builder)
  {
    builder.ToTable("run_task_outputs");

    builder.HasKey(output => new { output.RunId, output.JobId, output.OutputName });
    builder.HasOne<RunState>().WithMany(run => run.TaskOutputs).HasForeignKey(output => output.RunId).OnDelete(DeleteBehavior.Cascade);
    builder.HasOne<RunTask>().WithMany().HasForeignKey(output => new { output.RunId, output.JobId }).OnDelete(DeleteBehavior.Cascade);

    builder.Property(output => output.OutputName).HasMaxLength(ResourceLimits.OutputNameMaxLength);
  }
}

public sealed class RunTaskOutput
{
  public Guid RunId { get; set; }
  public Guid JobId { get; set; }
  public string OutputName { get; set; } = null!;
  public Guid? ResourceId { get; set; }
}
