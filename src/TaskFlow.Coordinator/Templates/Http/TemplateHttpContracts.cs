using System.ComponentModel.DataAnnotations;

using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Templates.Http;

public sealed record TemplateParamHttpRequest(
  string Name,
  string? Description = null,
  string? Default = null,
  bool Required = false);

public sealed record NodePositionHttp(double X, double Y);

public sealed record TemplateDefinitionHttpRequest(
  [property: MaxLength(RunLimits.MaxTasks)]
  SubmitRunTaskHttpRequest[] Tasks,
  string? Priority = null);

public sealed record CreateTemplateHttpRequest(
  string Name,
  TemplateDefinitionHttpRequest Definition,
  string? Description = null,
  TemplateParamHttpRequest[]? Params = null,
  Dictionary<string, NodePositionHttp>? Layout = null,
  string? Note = null);

public sealed record CreateTemplateVersionHttpRequest(
  int BaseVersion,
  TemplateDefinitionHttpRequest Definition,
  TemplateParamHttpRequest[]? Params = null,
  Dictionary<string, NodePositionHttp>? Layout = null,
  string? Note = null);

public sealed record PatchTemplateHttpRequest(string? Name = null, string? Description = null);

public sealed record RunTemplateHttpRequest(
  int? Version = null,
  Dictionary<string, string>? Params = null,
  string? Name = null,
  string? Priority = null);

public sealed record TemplateSummaryHttpResponse(
  Guid Id,
  string Name,
  string? Description,
  int LatestVersion,
  int TaskCount,
  DateTimeOffset UpdatedAt,
  DateTimeOffset? ArchivedAt = null);

public sealed record TemplatePageHttpResponse(IReadOnlyList<TemplateSummaryHttpResponse> Items, Guid? NextAfter);

public sealed record TemplateVersionHttpResponse(
  int Version,
  TemplateDefinitionHttpRequest Definition,
  IReadOnlyList<TemplateParamHttpRequest> Params,
  IReadOnlyDictionary<string, NodePositionHttp> Layout,
  string? Note,
  DateTimeOffset CreatedAt)
{
  internal static TemplateVersionHttpResponse From(TemplateVersion version) =>
    new(
      version.Version,
      TemplateJson.Read<TemplateDefinitionHttpRequest>(version.Definition),
      TemplateJson.Read<TemplateParamHttpRequest[]>(version.Params),
      TemplateJson.Read<Dictionary<string, NodePositionHttp>>(version.Layout),
      version.Note,
      version.CreatedAt);
}

public sealed record TemplateVersionSummaryHttpResponse(int Version, DateTimeOffset CreatedAt, string? Note, int TaskCount);

public sealed record TemplateHttpResponse(
  Guid Id,
  string Name,
  string? Description,
  int LatestVersion,
  DateTimeOffset CreatedAt,
  DateTimeOffset UpdatedAt,
  TemplateVersionHttpResponse Version,
  DateTimeOffset? ArchivedAt = null)
{
  internal static TemplateHttpResponse From(Template template, TemplateVersion version) =>
    new(
      template.Id,
      template.Name,
      template.Description,
      template.LatestVersion,
      template.CreatedAt,
      template.UpdatedAt,
      TemplateVersionHttpResponse.From(version),
      template.ArchivedAt);
}
