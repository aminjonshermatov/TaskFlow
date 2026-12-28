using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs.Http;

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
  string? TriggerRule = null)
{
  public SubmitJobHttpRequest ToJobRequest() =>
    new(Command, TimeoutSeconds, StartAt, Retry, Name ?? Key, Description, Tags);
}

public sealed partial record SubmitRunHttpRequest(
  [property: MaxLength(JobLimits.NameMaxLength)]
  string? Name,
  [property: MaxLength(RunLimits.MaxTasks)]
  SubmitRunTaskHttpRequest[] Tasks)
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

      if (job is not null && rule is { } validRule)
      {
        taskCommands.Add(new SubmitRunTaskCommand(task.Key, job, [.. seen], validRule));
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

    errors = null;
    command = new SubmitRunCommand(request.Name, taskCommands);
    return true;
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
  int Reopens);

public sealed record RunHttpResponse(
  Guid Id,
  string? Name,
  string Status,
  DateTimeOffset CreatedAt,
  DateTimeOffset? FinishedAt,
  IReadOnlyList<RunTaskHttpResponse> Tasks,
  IReadOnlyList<string[]> Edges);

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
