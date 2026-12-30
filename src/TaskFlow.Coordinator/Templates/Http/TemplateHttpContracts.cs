using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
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
  SubmitRunTaskHttpRequest[] Tasks);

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
  string? Name = null);

public sealed record TemplateSummaryHttpResponse(
  Guid Id,
  string Name,
  string? Description,
  int LatestVersion,
  int TaskCount,
  DateTimeOffset UpdatedAt);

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
  TemplateVersionHttpResponse Version)
{
  internal static TemplateHttpResponse From(Template template, TemplateVersion version) =>
    new(
      template.Id,
      template.Name,
      template.Description,
      template.LatestVersion,
      template.CreatedAt,
      template.UpdatedAt,
      TemplateVersionHttpResponse.From(version));
}

public sealed record ValidatedTemplateVersion(
  SubmitRunCommand Command,
  string Definition,
  string Params,
  string Layout,
  int TaskCount);

public static class TemplateValidation
{
  public static void ValidateName(string? name, Dictionary<string, string[]> errors)
  {
    ArgumentNullException.ThrowIfNull(errors);
    if (string.IsNullOrWhiteSpace(name))
    {
      errors["Name"] = ["Name is required."];
    }
    else if (SubmitJobHttpRequest.TextError("Name", name, TemplateColumns.NameMaxLength, allowLineBreaks: false) is { } error)
    {
      errors["Name"] = [error];
    }
  }

  public static void ValidateDescription(string? description, Dictionary<string, string[]> errors)
  {
    ArgumentNullException.ThrowIfNull(errors);
    if (SubmitJobHttpRequest.TextError("Description", description, TemplateColumns.DescriptionMaxLength, allowLineBreaks: true) is { } error)
    {
      errors["Description"] = [error];
    }
  }

  public static bool TryValidateVersion(
    TemplateDefinitionHttpRequest? definition,
    TemplateParamHttpRequest[]? parameters,
    Dictionary<string, NodePositionHttp>? layout,
    string? note,
    Dictionary<string, string[]> errors,
    [NotNullWhen(true)] out ValidatedTemplateVersion? version)
  {
    ArgumentNullException.ThrowIfNull(errors);
    version = null;
    TemplateParameters.ValidateDeclarations(parameters, errors);
    if (SubmitJobHttpRequest.TextError("Note", note, TemplateColumns.NoteMaxLength, allowLineBreaks: false) is { } noteError)
    {
      errors["Note"] = [noteError];
    }

    if (definition?.Tasks is not { } tasks)
    {
      errors["Definition.Tasks"] = ["A template defines its tasks."];
      return false;
    }
    if (tasks.Any(task => task?.StartAt is not null))
    {
      errors["Definition.Tasks"] = ["A template run starts when it is launched; startAt is not allowed in its tasks."];
      return false;
    }
    if (!SubmitRunHttpRequest.TryToCommand(new SubmitRunHttpRequest(null, tasks), out var command, out var runErrors))
    {
      foreach (var (field, messages) in runErrors)
      {
        errors[$"Definition.{field}"] = messages;
      }
      return false;
    }

    var keys = command.Tasks.Select(task => task.Key).ToHashSet(StringComparer.Ordinal);
    foreach (var (key, position) in layout ?? [])
    {
      if (!keys.Contains(key))
      {
        errors[$"Layout.{key}"] = [$"There is no task '{key}'."];
      }
      else if (position is null || !double.IsFinite(position.X) || !double.IsFinite(position.Y)
        || Math.Abs(position.X) > MaxCoordinate || Math.Abs(position.Y) > MaxCoordinate)
      {
        errors[$"Layout.{key}"] = [$"A position has finite x and y within ±{MaxCoordinate}."];
      }
    }

    if (errors.Count > 0)
    {
      return false;
    }

    version = new ValidatedTemplateVersion(
      command,
      TemplateJson.Write(definition),
      TemplateJson.Write(parameters ?? []),
      TemplateJson.Write(layout ?? []),
      command.Tasks.Count);
    return true;
  }

  private const double MaxCoordinate = 1_000_000;
}
