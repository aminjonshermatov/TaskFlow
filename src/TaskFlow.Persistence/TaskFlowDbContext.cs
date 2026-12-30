using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

using Npgsql;

using TaskFlow.Persistence.Entities;

namespace TaskFlow.Persistence;

public sealed class TaskFlowDbContext(DbContextOptions<TaskFlowDbContext> options)
  : DbContext(options)
{
  public DbSet<JobState> Jobs { get; set; } = null!;

  public DbSet<JobLogBatch> JobLogBatches { get; set; } = null!;

  public DbSet<JobLogSegment> JobLogSegments { get; set; } = null!;

  public DbSet<Worker> Workers { get; set; } = null!;

  public DbSet<Resource> Resources { get; set; } = null!;

  public DbSet<Trigger> Triggers { get; set; } = null!;

  public DbSet<TriggerFire> TriggerFires { get; set; } = null!;

  public DbSet<Template> Templates { get; set; } = null!;

  public DbSet<TemplateVersion> TemplateVersions { get; set; } = null!;

  public static void ConfigureOptions(
    DbContextOptionsBuilder builder, string connectionString, Action<NpgsqlDataSourceBuilder>? configureDataSource = null)
  {
    builder
      .UseNpgsql(connectionString, npgsql =>
      {
        if (configureDataSource is not null)
        {
          npgsql.ConfigureDataSource(configureDataSource);
        }
      })
      .UseSnakeCaseNamingConvention();
  }
  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    base.OnModelCreating(modelBuilder);
    modelBuilder.HasPostgresExtension("pg_trgm");
    modelBuilder.ApplyConfigurationsFromAssembly(typeof(TaskFlowDbContext).Assembly);
    modelBuilder.AddInboxStateEntity();
    modelBuilder.AddOutboxStateEntity();
    modelBuilder.AddOutboxMessageEntity();
  }
}

public sealed class TaskFlowDbContextFactory : IDesignTimeDbContextFactory<TaskFlowDbContext>
{
  public TaskFlowDbContext CreateDbContext(string[] args)
  {
    var optionsBuilder = new DbContextOptionsBuilder<TaskFlowDbContext>();
    TaskFlowDbContext.ConfigureOptions(optionsBuilder, "");
    return new(optionsBuilder.Options);
  }
}
