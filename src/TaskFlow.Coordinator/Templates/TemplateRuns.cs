using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Templates.Http;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Templates;

public abstract record TemplateRunPlan
{
  public sealed record Ready(SubmitRunCommand Command, RunOrigin Origin, byte[] Fingerprint) : TemplateRunPlan;
  public sealed record NotFound(string Reason) : TemplateRunPlan;
  public sealed record Archived(string Reason) : TemplateRunPlan;
  public sealed record Invalid(Dictionary<string, string[]> Errors) : TemplateRunPlan;
}

public static class TemplateRuns
{
  public static async Task<TemplateRunPlan> PlanAsync(
    TaskFlowDbContext db,
    Guid templateId,
    int? version,
    IReadOnlyDictionary<string, string>? parameters,
    string? name,
    string? priority,
    Guid? triggerId,
    string errorPrefix,
    CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(db);
    var template = await db.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.Id == templateId, ct);
    if (template is null)
    {
      return new TemplateRunPlan.NotFound($"Template {templateId} does not exist.");
    }

    if (template.ArchivedAt is not null)
    {
      return new TemplateRunPlan.Archived($"Template '{template.Name}' is archived; restore it to run it.");
    }

    var number = version ?? template.LatestVersion;
    var stored = await db.TemplateVersions.AsNoTracking()
      .SingleOrDefaultAsync(v => v.TemplateId == templateId && v.Version == number, ct);
    if (stored is null)
    {
      return new TemplateRunPlan.NotFound($"Template {templateId} has no version {number}.");
    }

    var errors = new Dictionary<string, string[]>();
    if (SubmitJobHttpRequest.TextError($"{errorPrefix}Name", name, Contracts.Jobs.JobLimits.NameMaxLength, allowLineBreaks: false) is { } nameError)
    {
      errors[$"{errorPrefix}Name"] = [nameError];
    }

    if (JobPriorityNames.ErrorOf(priority) is { } priorityError)
    {
      errors[$"{errorPrefix}Priority"] = [priorityError];
    }

    var declared = TemplateJson.Read<TemplateParamHttpRequest[]>(stored.Params);
    var resolved = TemplateParameters.Resolve(declared, parameters, $"{errorPrefix}Params", errors);
    var definition = TemplateJson.Read<TemplateDefinitionHttpRequest>(stored.Definition);
    var runName = string.IsNullOrWhiteSpace(name) ? template.Name : name;
    if (!SubmitRunHttpRequest.TryToCommand(new SubmitRunHttpRequest(runName, definition.Tasks, definition.Priority), out var command, out var runErrors))
    {
      foreach (var (field, messages) in runErrors)
      {
        errors[$"{errorPrefix}Definition.{field}"] = messages;
      }
    }
    if (errors.Count > 0 || resolved is null || command is null)
    {
      return new TemplateRunPlan.Invalid(errors);
    }

    var origin = new RunOrigin(triggerId, templateId, number, resolved);
    var prioritized = command with { Priority = JobPriorityNames.Parse(priority) ?? command.Priority };
    return new TemplateRunPlan.Ready(prioritized, origin, Fingerprint(templateId, version, name, parameters, priority));
  }

  public static string Describe(Dictionary<string, string[]> errors) =>
    string.Join(" ", errors.Select(error => $"{error.Key}: {string.Join(" ", error.Value)}"));

  private static byte[] Fingerprint(Guid templateId, int? version, string? name, IReadOnlyDictionary<string, string>? parameters, string? priority)
  {
    var canonical = new TemplateRunFingerprintV1(
      1,
      templateId,
      version,
      name,
      [.. (parameters ?? new Dictionary<string, string>()).OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new[] { pair.Key, pair.Value })],
      priority);
    return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical, TemplateRunFingerprintJsonContext.Default.TemplateRunFingerprintV1));
  }
}

internal sealed record TemplateRunFingerprintV1(
  int Version,
  Guid TemplateId,
  int? TemplateVersion,
  string? Name,
  string[][] Params,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  string? Priority = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TemplateRunFingerprintV1))]
internal sealed partial class TemplateRunFingerprintJsonContext : JsonSerializerContext;
