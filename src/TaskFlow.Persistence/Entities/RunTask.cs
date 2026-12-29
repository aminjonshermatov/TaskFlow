using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TaskFlow.Contracts.Runs;

namespace TaskFlow.Persistence.Entities;

internal sealed class RunTaskConfiguration : IEntityTypeConfiguration<RunTask>
{
  public void Configure(EntityTypeBuilder<RunTask> builder)
  {
    builder.ToTable("run_tasks");

    builder.HasKey(task => new { task.RunId, task.JobId });
    builder.HasIndex(task => new { task.RunId, task.TaskKey }).IsUnique();
    builder.HasOne<RunState>().WithMany(run => run.Tasks).HasForeignKey(task => task.RunId);
    builder.HasOne<JobState>().WithOne().HasForeignKey<RunTask>(task => task.JobId);

    builder.Property(task => task.TaskKey).HasMaxLength(RunLimits.TaskKeyMaxLength);
  }
}

public sealed class RunTask
{
  public Guid RunId { get; set; }
  public Guid JobId { get; set; }
  public string TaskKey { get; set; } = null!;
  public TriggerRule TriggerRule { get; set; } = TriggerRule.AllSuccess;
  public string? Status { get; set; }
  public bool Released { get; set; }
  public List<string>? ParentOutputs { get; set; }
}
