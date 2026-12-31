using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text.Json.Serialization;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Coordinator.Resources.Http;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Jobs.Http;

public sealed record RetryHttpRequest(
  [property: Range(JobLimits.MaxAttemptsMin, JobLimits.MaxAttemptsMax)]
  int? MaxAttempts = null,
  string[]? RetryOn = null,
  [property: Range(JobLimits.BackoffSecondsMin, JobLimits.BackoffSecondsMax)]
  int? BackoffSeconds = null);

public sealed record SubmitJobHttpRequest(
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
  [property: MaxLength(ResourceLimits.MaxInputsPerJob)]
  JobInputHttpRequest[]? Inputs = null,
  [property: MaxLength(ResourceLimits.MaxOutputsPerJob)]
  JobOutputHttpRequest[]? Outputs = null,
  Dictionary<string, string>? Params = null,
  [property: Range(JobLimits.MemoryMiBMin, JobLimits.MemoryMiBMax)]
  int? MemoryMiB = null,
  [property: Range(JobLimits.CpuMillisMin, JobLimits.CpuMillisMax)]
  int? CpuMillis = null,
  [property: Range(JobLimits.HoldMinutesMin, JobLimits.HoldMinutesMax)]
  int? HoldMinutes = null,
  string? Priority = null)
{
  public static void ValidateParams(IReadOnlyDictionary<string, string>? parameters, Dictionary<string, string[]> errors)
  {
    ArgumentNullException.ThrowIfNull(errors);
    if (parameters is null)
    {
      return;
    }
    if (parameters.Count > JobParams.MaxParams)
    {
      errors["Params"] = [$"At most {JobParams.MaxParams} parameters are allowed."];
      return;
    }
    foreach (var (name, value) in parameters)
    {
      if (!JobParams.IsValidName(name))
      {
        errors[$"Params.{name}"] = [$"A parameter name must match [a-z][a-z0-9_]{{0,{JobParams.NameMaxLength - 1}}}."];
      }
      else if (!JobParams.IsValidValue(value))
      {
        errors[$"Params.{name}"] = [$"A value is at most {JobParams.ValueMaxLength} characters without NUL."];
      }
    }
  }

  public static bool TryToCommand(
    SubmitJobHttpRequest request,
    [NotNullWhen(true)] out SubmitJobCommand? command,
    [NotNullWhen(false)] out Dictionary<string, string[]>? errors)
  {
    errors = [];
    if (string.IsNullOrWhiteSpace(request.Command))
    {
      errors["Command"] = ["Command must not be empty."];
    }

    if (request.TimeoutSeconds is < JobLimits.TimeoutSecondsMin or > JobLimits.TimeoutSecondsMax)
    {
      errors["TimeoutSeconds"] = [OutOfRange("Timeout", JobLimits.TimeoutSecondsMin, JobLimits.TimeoutSecondsMax)];
    }

    if (request.MemoryMiB is < JobLimits.MemoryMiBMin or > JobLimits.MemoryMiBMax)
    {
      errors["MemoryMiB"] = [OutOfRange("Memory limit", JobLimits.MemoryMiBMin, JobLimits.MemoryMiBMax)];
    }
    if (request.CpuMillis is < JobLimits.CpuMillisMin or > JobLimits.CpuMillisMax)
    {
      errors["CpuMillis"] = [OutOfRange("CPU limit", JobLimits.CpuMillisMin, JobLimits.CpuMillisMax)];
    }

    if (request.HoldMinutes is < JobLimits.HoldMinutesMin or > JobLimits.HoldMinutesMax)
    {
      errors["HoldMinutes"] = [OutOfRange("Sandbox hold", JobLimits.HoldMinutesMin, JobLimits.HoldMinutesMax)];
    }

    if (JobPriorityNames.ErrorOf(request.Priority) is { } priorityError)
    {
      errors["Priority"] = [priorityError];
    }

    if (TextError("Name", request.Name, JobLimits.NameMaxLength, allowLineBreaks: false) is { } nameError)
    {
      errors["Name"] = [nameError];
    }

    if (TextError("Description", request.Description, JobLimits.DescriptionMaxLength, allowLineBreaks: true) is { } descriptionError)
    {
      errors["Description"] = [descriptionError];
    }

    if (request.Tags is not null && JobTags.Validate(request.Tags) is { } tagsError)
    {
      errors["Tags"] = [tagsError];
    }

    RetryOn? retryOn = null;
    if (request.Retry is not null)
    {
      if (request.Retry.MaxAttempts is < JobLimits.MaxAttemptsMin or > JobLimits.MaxAttemptsMax)
      {
        errors["Retry.MaxAttempts"] = [OutOfRange("Max attempts", JobLimits.MaxAttemptsMin, JobLimits.MaxAttemptsMax)];
      }
      if (request.Retry.BackoffSeconds is < JobLimits.BackoffSecondsMin or > JobLimits.BackoffSecondsMax)
      {
        errors["Retry.BackoffSeconds"] = [OutOfRange("Backoff", JobLimits.BackoffSecondsMin, JobLimits.BackoffSecondsMax)];
      }

      if (request.Retry.RetryOn is not null)
      {
        var flags = RetryOn.None;
        foreach (var retryString in request.Retry.RetryOn)
        {
          if (RetryOnNames.Parse(retryString) is not { } flag)
          {
            errors["Retry.RetryOn"] = [$"Invalid: {retryString}"];
            break;
          }
          if (flags.HasFlag(flag))
          {
            errors["Retry.RetryOn"] = [$"Duplicate: {retryString}"];
            break;
          }
          flags |= flag;
        }
        retryOn = flags;
      }
    }

    ValidateResources(request.Inputs, request.Outputs, errors);
    ValidateParams(request.Params, errors);

    if (errors.Count > 0)
    {
      command = null;
      return false;
    }

    errors = null;
    command = new SubmitJobCommand(
      Command: request.Command,
      StartAt: request.StartAt,
      TimeoutSeconds: request.TimeoutSeconds,
      MaxAttempts: request.Retry?.MaxAttempts ?? 1,
      RetryOn: retryOn ?? RetryOn.Lost,
      BackoffSeconds: request.Retry?.BackoffSeconds ?? 0,
      Name: request.Name,
      Description: request.Description,
      Tags: request.Tags,
      Inputs: request.Inputs is null ? null : [.. request.Inputs.Select(input => new SubmitJobInput(input.ResourceId, input.Path))],
      Outputs: request.Outputs is null ? null : [.. request.Outputs.Select(output => new SubmitJobOutput(output.Name, output.Path))],
      Params: request.Params is null ? null : new Dictionary<string, string>(request.Params, StringComparer.Ordinal),
      MemoryMiB: request.MemoryMiB,
      CpuMillis: request.CpuMillis,
      HoldMinutes: request.HoldMinutes,
      Priority: JobPriorityNames.Parse(request.Priority));
    return true;
  }

  internal static void ValidateResources(
    JobInputHttpRequest[]? inputs,
    JobOutputHttpRequest[]? outputs,
    Dictionary<string, string[]> errors,
    string prefix = "")
  {
    var inputList = inputs ?? [];
    if (inputList.Length > ResourceLimits.MaxInputsPerJob)
    {
      errors[$"{prefix}Inputs"] = [$"A job has at most {ResourceLimits.MaxInputsPerJob} inputs."];
    }
    List<string> paths = [];
    for (var i = 0; i < inputList.Length; i++)
    {
      var path = inputList[i].Path ?? ResourcePaths.DefaultInputDirectory;
      if (ResourcePaths.Error("Path", path) is { } pathError)
      {
        errors[$"{prefix}Inputs[{i}].Path"] = [pathError];
      }
      else
      {
        paths.Add(path);
      }
    }

    var outputList = outputs ?? [];
    if (outputList.Length > ResourceLimits.MaxOutputsPerJob)
    {
      errors[$"{prefix}Outputs"] = [$"A job has at most {ResourceLimits.MaxOutputsPerJob} outputs."];
    }
    HashSet<string> names = new(StringComparer.Ordinal);
    HashSet<string> baseNames = new(StringComparer.Ordinal);
    for (var i = 0; i < outputList.Length; i++)
    {
      var output = outputList[i];
      if (output.Name is null || !ResourcePaths.IsOutputName(output.Name))
      {
        errors[$"{prefix}Outputs[{i}].Name"] = ["Name must be 1–64 characters of a–z, 0–9, '_' or '-'."];
      }
      else if (!names.Add(output.Name))
      {
        errors[$"{prefix}Outputs[{i}].Name"] = [$"Duplicate output name '{output.Name}'."];
      }
      if (ResourcePaths.Error("Path", output.Path) is { } pathError)
      {
        errors[$"{prefix}Outputs[{i}].Path"] = [pathError];
      }
      else if (paths.FirstOrDefault(other => ResourcePaths.Overlap(other, output.Path)) is { } other)
      {
        errors[$"{prefix}Outputs[{i}].Path"] = [$"Path '{output.Path}' overlaps the input directory '{other}'."];
      }
      else if (!baseNames.Add(ResourcePaths.BaseName(output.Path)))
      {
        errors[$"{prefix}Outputs[{i}].Path"] = [$"Another output also ends with '{ResourcePaths.BaseName(output.Path)}'; an output is packed under its own name, so these names must differ."];
      }
    }
  }

  private static string OutOfRange(string field, int min, int max) =>
    $"{field} must be between {min} and {max}.";

  internal static string? TextError(string field, string? value, int maxLength, bool allowLineBreaks)
  {
    if (value is null)
    {
      return null;
    }
    if (string.IsNullOrWhiteSpace(value))
    {
      return $"{field} must not be empty or whitespace; omit it instead.";
    }
    if (value.Length > maxLength)
    {
      return $"{field} must be at most {maxLength} characters.";
    }
    foreach (var c in value)
    {
      if (char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t'))
      {
        return allowLineBreaks
          ? $"{field} must not contain control characters other than line breaks and tabs."
          : $"{field} must not contain control characters or line breaks.";
      }
    }
    return null;
  }
}

public sealed record JobInputHttpRequest(Guid ResourceId, string? Path = null);

public sealed record JobOutputHttpRequest(string Name, string Path);

public sealed record JobInputHttpResponse(
  Guid? ResourceId,
  string Path,
  string? ParentKey,
  string? Output,
  string? ParentStatus,
  ResourceHttpResponse? Resource = null);

public sealed record JobOutputHttpResponse(string Name, string Path, ResourceHttpResponse? Resource);

public sealed record RetryJobHttpRequest(int? Attempt, string? Downstream);

public sealed record RetryHttpResponse(
  int MaxAttempts,
  string[] RetryOn,
  int BackoffSeconds);

public sealed record JobHttpResponse(
    Guid Id,
    string Command,
    string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Description,
    IReadOnlyList<string> Tags,
    int TimeoutSeconds,
    int? MemoryMiB,
    int? CpuMillis,
    int? HoldMinutes,
    string Priority,
    RetryHttpResponse Retry,
    int CurrentAttempt,
    int AttemptLimit,
    int Reopens,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset StartAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? FinishedAt,
    Guid? RunId,
    string? TaskKey,
    Guid? TriggerId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<JobAttemptHttpResponse>? Attempts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<JobInputHttpResponse>? Inputs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<JobOutputHttpResponse>? Outputs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string>? Params = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? TerminalEnabled = null)
{
  public static readonly Expression<Func<JobState, JobHttpResponse>> Projection =
    job => new(
      Id: job.CorrelationId,
      Command: job.Command,
      Name: job.Name,
      Description: null,
      Tags: job.Tags,
      TimeoutSeconds: job.TimeoutSeconds,
      MemoryMiB: job.MemoryMiB,
      CpuMillis: job.CpuMillis,
      HoldMinutes: job.HoldMinutes,
      Priority: JobPriorityNames.ToName(job.Priority),
      Retry: new RetryHttpResponse(
        MaxAttempts: job.MaxAttempts,
        RetryOn: RetryOnNames.ToNames(job.RetryOn),
        BackoffSeconds: job.BackoffSeconds),
      CurrentAttempt: job.CurrentAttempt,
      AttemptLimit: job.AttemptLimit,
      Reopens: job.Reopens,
      Status: job.CurrentState,
      CreatedAt: job.CreatedAt,
      StartAt: job.StartAt,
      DueAt: job.DueAt,
      FinishedAt: job.FinishedAt,
      RunId: job.RunId,
      TaskKey: job.TaskKey,
      TriggerId: job.TriggerId,
      Attempts: null);

  private static readonly Lazy<Func<JobState, JobHttpResponse>> Compiled = new(() => Projection.Compile());

  public static JobHttpResponse FromDomain(JobState job) => Compiled.Value(job);

  public static JobHttpResponse WithAttempts(
    JobState job,
    IReadOnlyList<Resource>? outputResources = null,
    IReadOnlyList<Resource>? inputResources = null)
  {
    var inputsById = (inputResources ?? []).ToDictionary(resource => resource.Id);
    return FromDomain(job) with
    {
      Description = job.Description,
      Params = job.Params,
      Attempts = [.. job.Attempts.OrderBy(attempt => attempt.Attempt).Select(JobAttemptHttpResponse.FromDomain)],
      Inputs = [.. job.Inputs.OrderBy(input => input.Ordinal).Select(input => InputOf(input, inputsById))],
      Outputs = [.. job.Outputs.Select(output => new JobOutputHttpResponse(
        output.Name,
        output.Path,
        outputResources?.FirstOrDefault(resource => resource.OutputName == output.Name) is { } resource
          ? ResourceHttpResponse.From(resource)
          : null))],
    };
  }

  private static JobInputHttpResponse InputOf(JobInput input, Dictionary<Guid, Resource> resources) =>
    new(
      input.ResourceId,
      input.Path,
      input.ParentKey,
      input.OutputName,
      input.ParentStatus,
      input.ResourceId is { } id && resources.TryGetValue(id, out var resource) ? ResourceHttpResponse.From(resource, withFiles: true) : null);
}

public sealed record JobAttemptHttpResponse(
  int Attempt,
  string? WorkerId,
  string? Result,
  int? ExitCode,
  string? Error,
  DateTimeOffset? StartedAt,
  DateTimeOffset? FinishedAt,
  int? MemoryMiB,
  int? CpuMillis,
  DateTimeOffset? TerminalOpenedAt,
  DateTimeOffset? SandboxHeldUntil,
  DateTimeOffset? SandboxReleasedAt,
  DateTimeOffset? PausedAt,
  DateTimeOffset? PausedUntil,
  bool SandboxHoldRefused)
{
  public static JobAttemptHttpResponse FromDomain(JobAttempt attempt) => new(
    Attempt: attempt.Attempt,
    WorkerId: attempt.WorkerId,
    Result: attempt.Result is { } result ? ResultName(result) : null,
    ExitCode: attempt.ExitCode,
    Error: attempt.Error,
    StartedAt: attempt.StartedAt,
    FinishedAt: attempt.FinishedAt,
    MemoryMiB: attempt.MemoryMiB,
    CpuMillis: attempt.CpuMillis,
    TerminalOpenedAt: attempt.TerminalOpenedAt,
    SandboxHeldUntil: attempt.SandboxHeldUntil,
    SandboxReleasedAt: attempt.SandboxReleasedAt,
    PausedAt: attempt.PausedAt,
    PausedUntil: attempt.PausedUntil,
    SandboxHoldRefused: attempt.SandboxHoldRefused);

  private static string ResultName(JobResult result) => result switch
  {
    JobResult.Succeeded => JobStatus.Succeeded,
    JobResult.Failed => JobStatus.Failed,
    JobResult.TimedOut => JobStatus.TimedOut,
    JobResult.Canceled => JobStatus.Canceled,
    JobResult.Lost => JobStatus.Lost,
    JobResult.OutOfMemory => JobStatus.OutOfMemory,
    _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
  };
}

public sealed record JobTagHttpResponse(
  string Tag,
  int Count);

public sealed record JobPageHttpResponse(
  IReadOnlyList<JobHttpResponse> Items,
  Guid? NextAfter);
