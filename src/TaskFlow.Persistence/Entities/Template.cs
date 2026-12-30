using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaskFlow.Persistence.Entities;

internal sealed class TemplateConfiguration : IEntityTypeConfiguration<Template>
{
  public void Configure(EntityTypeBuilder<Template> builder)
  {
    builder.ToTable("templates");

    builder.HasKey(template => template.Id);
    builder.HasIndex(template => template.NormalizedName).IsUnique().HasFilter("archived_at is null");

    builder.Property(template => template.Name).HasMaxLength(TemplateColumns.NameMaxLength);
    builder.Property(template => template.NormalizedName).HasMaxLength(TemplateColumns.NameMaxLength);
    builder.Property(template => template.Description).HasMaxLength(TemplateColumns.DescriptionMaxLength);
  }
}

internal sealed class TemplateVersionConfiguration : IEntityTypeConfiguration<TemplateVersion>
{
  public void Configure(EntityTypeBuilder<TemplateVersion> builder)
  {
    builder.ToTable("template_versions");

    builder.HasKey(version => new { version.TemplateId, version.Version });
    builder.HasOne<Template>().WithMany().HasForeignKey(version => version.TemplateId).OnDelete(DeleteBehavior.Cascade);

    builder.Property(version => version.Definition).HasColumnType("jsonb");
    builder.Property(version => version.Params).HasColumnType("jsonb");
    builder.Property(version => version.Layout).HasColumnType("jsonb");
    builder.Property(version => version.Note).HasMaxLength(TemplateColumns.NoteMaxLength);
  }
}

public static class TemplateColumns
{
  public const int NameMaxLength = 100;
  public const int DescriptionMaxLength = 2000;
  public const int NoteMaxLength = 200;
}

public sealed class Template
{
  public Guid Id { get; set; }
  public string Name { get; set; } = null!;
  public string NormalizedName { get; set; } = null!;
  public string? Description { get; set; }
  public int LatestVersion { get; set; }
  public DateTimeOffset? ArchivedAt { get; set; }
  public DateTimeOffset CreatedAt { get; set; }
  public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TemplateVersion
{
  public Guid TemplateId { get; set; }
  public int Version { get; set; }
  public string Definition { get; set; } = null!;
  public string Params { get; set; } = null!;
  public string Layout { get; set; } = null!;
  public int TaskCount { get; set; }
  public string? Note { get; set; }
  public DateTimeOffset CreatedAt { get; set; }
}
