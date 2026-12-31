using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Resources;

using TriggerRuleKind = TaskFlow.Contracts.Runs.TriggerRule;

namespace TaskFlow.Coordinator.Runs.Http;

public sealed record SubmitRunTaskHttpRequest(
  [property: MaxLength(RunLimits.TaskKeyMaxLength)]
  string Key,
  string Command,
  [property: Range(JobLimits.TimeoutSecondsMin, JobLimits.TimeoutSecondsMax)]
  int TimeoutSeconds,
  DateTimeOffset? StartAt = null,
  RetryHttpRequest? Retry = null,
  [property: MaxLength(JobLimits.NameMaxLength)]
  string? Name = null,
  [property: MaxLength(JobLimits.DescriptionMaxLength)]
  string? Description = null,
  [property: MaxLength(JobLimits.MaxTags)]
  string[]? Tags = null,
  string[]? DependsOn = null,
  string? TriggerRule = null,
  [property: MaxLength(ResourceLimits.MaxInputsPerJob)]
  JobInputHttpRequest[]? Inputs = null,
  [property: MaxLength(ResourceLimits.MaxOutputsPerJob)]
  JobOutputHttpRequest[]? Outputs = null,
  JsonElement? ParentOutputs = null,
  Dictionary<string, string>? Params = null,
  [property: Range(JobLimits.MemoryMiBMin, JobLimits.MemoryMiBMax)]
  int? MemoryMiB = null,
  [property: Range(JobLimits.CpuMillisMin, JobLimits.CpuMillisMax)]
  int? CpuMillis = null,
  [property: Range(JobLimits.HoldMinutesMin, JobLimits.HoldMinutesMax)]
  int? HoldMinutes = null,
  string? Priority = null)
{
  public SubmitJobHttpRequest ToJobRequest() =>
    new(Command, TimeoutSeconds, StartAt, Retry, Name ?? Key, Description, Tags, Inputs, Outputs, Params, MemoryMiB, CpuMillis, HoldMinutes, Priority);
}

public sealed partial record SubmitRunHttpRequest(
  [property: MaxLength(JobLimits.NameMaxLength)]
  string? Name,
  [property: MaxLength(RunLimits.MaxTasks)]
  SubmitRunTaskHttpRequest[] Tasks,
  string? Priority = null)
{
  public static bool TryToCommand(
    SubmitRunHttpRequest request,
    [NotNullWhen(true)] out SubmitRunCommand? command,
    [NotNullWhen(false)] out Dictionary<string, string[]>? errors)
  {
    errors = [];
    command = null;

    if (SubmitJobHttpRequest.TextError("Name", request.Name, JobLimits.NameMaxLength, allowLineBreaks: false) is { } nameError)
    {
      errors["Name"] = [nameError];
    }

    if (JobPriorityNames.ErrorOf(request.Priority) is { } priorityError)
    {
      errors["Priority"] = [priorityError];
    }

    var tasks = request.Tasks ?? [];
    if (tasks.Length is < 1 or > RunLimits.MaxTasks)
    {
      errors["Tasks"] = [$"A run must have between 1 and {RunLimits.MaxTasks} tasks."];
      return false;
    }

    for (var i = 0; i < tasks.Length; i++)
    {
      if (tasks[i] is null)
      {
        errors[$"Tasks[{i}]"] = ["A task must be an object, not null."];
      }
    }
    if (errors.Count > 0)
    {
      return false;
    }

    var keys = new HashSet<string>(StringComparer.Ordinal);
    for (var i = 0; i < tasks.Length; i++)
    {
      var key = tasks[i].Key;
      if (string.IsNullOrEmpty(key) || !TaskKeyPattern().IsMatch(key))
      {
        errors[$"Tasks[{i}].Key"] = [$"Key must be 1–{RunLimits.TaskKeyMaxLength} characters of a-z, 0-9, '_' and '-'."];
      }
      else if (!keys.Add(key))
      {
        errors[$"Tasks[{i}].Key"] = [$"Duplicate key '{key}'."];
      }
    }

    var taskCommands = new List<SubmitRunTaskCommand>(tasks.Length);
    var edges = 0;
    for (var i = 0; i < tasks.Length; i++)
    {
      var task = tasks[i];
      if (!SubmitJobHttpRequest.TryToCommand(task.ToJobRequest(), out var job, out var jobErrors))
      {
        foreach (var (field, messages) in jobErrors)
        {
          errors[$"Tasks[{i}].{field}"] = messages;
        }
      }

      var dependsOn = task.DependsOn ?? [];
      var seen = new HashSet<string>(StringComparer.Ordinal);
      for (var j = 0; j < dependsOn.Length; j++)
      {
        var parent = dependsOn[j];
        var error = parent == task.Key ? "A task cannot depend on itself."
          : !keys.Contains(parent) ? $"Unknown task '{parent}'."
          : !seen.Add(parent) ? $"Duplicate dependency '{parent}'."
          : null;
        if (error is not null)
        {
          errors[$"Tasks[{i}].DependsOn[{j}]"] = [error];
        }
      }
      edges += seen.Count;

      var rule = task.TriggerRule is null ? TriggerRuleKind.AllSuccess : TriggerRuleNames.Parse(task.TriggerRule);
      if (rule is null)
      {
        errors[$"Tasks[{i}].TriggerRule"] = [$"Unknown trigger rule '{task.TriggerRule}'. Allowed: {string.Join(", ", TriggerRuleNames.All.Order(StringComparer.Ordinal))}."];
      }

      var parentOutputs = ParseParentOutputs(task.ParentOutputs, out var parentOutputsError);
      if (parentOutputsError is not null)
      {
        errors[$"Tasks[{i}].ParentOutputs"] = [parentOutputsError];
      }

      if (job is not null && rule is { } validRule && parentOutputsError is null)
      {
        taskCommands.Add(new SubmitRunTaskCommand(task.Key, job, [.. seen], validRule, parentOutputs));
      }
    }

    if (edges > RunLimits.MaxEdges)
    {
      errors["Tasks"] = [$"A run must have at most {RunLimits.MaxEdges} dependencies; this one has {edges}."];
    }

    if (errors.Count > 0)
    {
      return false;
    }

    if (FindCycle(taskCommands) is { Count: > 0 } cycle)
    {
      errors["Tasks"] = [$"Tasks depend on each other in a cycle: {string.Join(", ", cycle)}."];
      return false;
    }

    ValidateParentOutputs(taskCommands, errors);
    if (errors.Count > 0)
    {
      return false;
    }

    errors = null;
    command = new SubmitRunCommand(request.Name, taskCommands, JobPriorityNames.Parse(request.Priority));
    return true;
  }

  private static IReadOnlyList<string>? ParseParentOutputs(JsonElement? value, out string? error)
  {
    error = null;
    switch (value)
    {
      case null:
      case { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined }:
        return null;
      case { ValueKind: JsonValueKind.String } text when text.GetString() == ParentOutputSelection.All:
        return null;
      case { ValueKind: JsonValueKind.String } text when text.GetString() == ParentOutputSelection.None:
        return [];
      case { ValueKind: JsonValueKind.Array } list
        when list.GetArrayLength() is > 0 and <= MaxParentOutputs
          && list.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String):
        return [.. list.EnumerateArray().Select(item => item.GetString()!)];
      default:
        error = $"ParentOutputs must be \"{ParentOutputSelection.All}\", \"{ParentOutputSelection.None}\" or a list of 1–{MaxParentOutputs} parents (\"build\") and parent outputs (\"build.dist\").";
        return null;
    }
  }

  private static void ValidateParentOutputs(List<SubmitRunTaskCommand> tasks, Dictionary<string, string[]> errors)
  {
    var byKey = tasks.ToDictionary(task => task.Key, StringComparer.Ordinal);
    for (var i = 0; i < tasks.Count; i++)
    {
      var task = tasks[i];
      var selection = task.ParentOutputs ?? [];
      var seen = new HashSet<string>(StringComparer.Ordinal);
      for (var j = 0; j < selection.Count; j++)
      {
        var item = selection[j];
        var parts = item.Split(ParentOutputSelection.Separator);
        var error = !seen.Add(item) ? $"Duplicate entry '{item}'."
          : parts.Length > 2 || !task.DependsOn.Contains(parts[0]) ? $"'{parts[0]}' is not a parent of this task."
          : parts.Length == 2 && !(byKey[parts[0]].Job.Outputs ?? []).Any(output => output.Name == parts[1])
            ? $"Task '{parts[0]}' declares no output '{parts[1]}'."
          : null;
        if (error is not null)
        {
          errors[$"Tasks[{i}].ParentOutputs[{j}]"] = [error];
        }
      }

      var parentDirectories = ParentOutputSelection.ParentDirectories(task, byKey);
      foreach (var output in task.Job.Outputs ?? [])
      {
        if (parentDirectories.FirstOrDefault(path => ResourcePaths.Overlap(path, output.Path)) is { } clash)
        {
          errors[$"Tasks[{i}].Outputs"] = [$"Output path '{output.Path}' overlaps '{clash}', where the outputs of a parent go."];
        }
      }
    }
  }

  public static IReadOnlyList<string> FindCycle(IReadOnlyList<SubmitRunTaskCommand> tasks)
  {
    var waiting = tasks.ToDictionary(task => task.Key, task => task.DependsOn.Count, StringComparer.Ordinal);
    var children = tasks
      .SelectMany(task => task.DependsOn.Select(parent => (parent, child: task.Key)))
      .ToLookup(edge => edge.parent, edge => edge.child, StringComparer.Ordinal);

    var ready = new Queue<string>(waiting.Where(entry => entry.Value == 0).Select(entry => entry.Key));
    while (ready.TryDequeue(out var key))
    {
      waiting.Remove(key);
      foreach (var child in children[key])
      {
        if (--waiting[child] == 0)
        {
          ready.Enqueue(child);
        }
      }
    }

    var remaining = waiting.Keys.ToHashSet(StringComparer.Ordinal);
    var parents = tasks.ToDictionary(task => task.Key, task => task.DependsOn, StringComparer.Ordinal);
    var outDegree = remaining.ToDictionary(key => key, key => children[key].Count(remaining.Contains), StringComparer.Ordinal);
    var sinks = new Queue<string>(outDegree.Where(entry => entry.Value == 0).Select(entry => entry.Key));
    while (sinks.TryDequeue(out var key))
    {
      remaining.Remove(key);
      foreach (var parent in parents[key].Where(remaining.Contains))
      {
        if (--outDegree[parent] == 0)
        {
          sinks.Enqueue(parent);
        }
      }
    }

    return [.. remaining.Order(StringComparer.Ordinal)];
  }

  private const int MaxParentOutputs = 64;

  [GeneratedRegex("^[a-z0-9_-]+$")]
  private static partial Regex TaskKeyPattern();
}

public sealed record RunTaskHttpResponse(
  Guid JobId,
  string Key,
  string? Name,
  string Status,
  string TriggerRule,
  int CurrentAttempt,
  int Reopens,
  IReadOnlyList<RunTaskOutputHttpResponse> Outputs);

public sealed record RunTaskOutputHttpResponse(string Name, Guid? ResourceId);

public sealed record RunHttpResponse(
  Guid Id,
  string? Name,
  string Status,
  DateTimeOffset CreatedAt,
  DateTimeOffset? FinishedAt,
  IReadOnlyList<RunTaskHttpResponse> Tasks,
  IReadOnlyList<string[]> Edges,
  Guid? TriggerId = null,
  Guid? TemplateId = null,
  int? TemplateVersion = null,
  IReadOnlyDictionary<string, string>? Params = null,
  string Priority = JobPriorityNames.Normal);

public sealed record RunSummaryHttpResponse(
  Guid Id,
  string? Name,
  string Status,
  DateTimeOffset CreatedAt,
  DateTimeOffset? FinishedAt,
  int TaskCount,
  IReadOnlyDictionary<string, int> TaskStatusCounts);

public sealed record RunPageHttpResponse(
  IReadOnlyList<RunSummaryHttpResponse> Items,
  Guid? NextAfter);
