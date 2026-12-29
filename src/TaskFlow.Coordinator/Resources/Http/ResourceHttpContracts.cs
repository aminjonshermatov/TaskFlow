using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

using TaskFlow.Contracts.Resources;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Resources.Http;

public sealed partial record CreateResourceHttpRequest(
  string Name,
  string[]? Files,
  long? Size,
  string? Sha256,
  int? TtlDays = null)
{
  public static bool TryValidate(
    CreateResourceHttpRequest request,
    [NotNullWhen(true)] out IReadOnlyList<string>? files,
    [NotNullWhen(false)] out Dictionary<string, string[]>? errors)
  {
    errors = [];
    if (string.IsNullOrEmpty(request.Name))
    {
      errors["Name"] = ["Name is required."];
    }
    else if (SubmitJobHttpRequest.TextError("Name", request.Name, ResourceLimits.NameMaxLength, allowLineBreaks: false) is { } nameError)
    {
      errors["Name"] = [nameError];
    }
    else if (request.Name.AsSpan().IndexOfAny('/', '\\') >= 0 || request.Name is "." or "..")
    {
      errors["Name"] = ["Name must be a file name: no '/' or '\\', not '.' or '..'."];
    }

    files = request.Files;
    if (request.Files is not { Length: > 0 and <= ResourceLimits.MaxFiles } list)
    {
      errors["Files"] = [$"Files must list 1–{ResourceLimits.MaxFiles} paths of the files in the archive."];
    }
    else if (list.Select((file, index) => (Error: ResourcePaths.Error($"Files[{index}]", file), Index: index)).FirstOrDefault(item => item.Error is not null) is { Error: { } fileError })
    {
      errors["Files"] = [fileError];
    }
    else if (ResourceFiles.FirstConflict(list) is { } conflict)
    {
      errors["Files"] = [$"'{conflict}' is listed twice, or both as a file and as a directory."];
    }

    if (request.Size is not { } size)
    {
      errors["Size"] = ["Size is required: the length of the content in bytes."];
    }
    else if (size is < 0 or > ResourceLimits.MaxSizeBytes)
    {
      errors["Size"] = [$"Size must be between 0 and {ResourceLimits.MaxSizeBytes} bytes."];
    }

    if (request.Sha256 is null || !Sha256Hex().IsMatch(request.Sha256))
    {
      errors["Sha256"] = ["Sha256 is required: the SHA-256 of the content as 64 lowercase hex characters."];
    }

    if (request.TtlDays is < ResourceLimits.TtlDaysMin or > ResourceLimits.TtlDaysMax)
    {
      errors["TtlDays"] = [$"TtlDays must be between {ResourceLimits.TtlDaysMin} and {ResourceLimits.TtlDaysMax}."];
    }

    if (errors.Count > 0 || request.Files is null)
    {
      files = null;
      return false;
    }
    files = request.Files;
    errors = null;
    return true;
  }
}

public sealed partial record CreateResourceHttpRequest
{
  [GeneratedRegex("^[0-9a-f]{64}$")]
  private static partial Regex Sha256Hex();
}

public sealed record ResourceUploadHttpResponse(
  Uri Url,
  string Method,
  IReadOnlyDictionary<string, string> Headers,
  DateTimeOffset ExpiresAt);

public sealed record ResourceCreatedHttpResponse(ResourceHttpResponse Resource, ResourceUploadHttpResponse Upload);

public sealed record ResourceCreatorHttpResponse(string Kind, Guid? JobId, int? Attempt, string? Output);

public sealed record ResourceHttpResponse(
  Guid Id,
  string Name,
  int FileCount,
  IReadOnlyList<string>? Files,
  string Status,
  long? Size,
  string? Sha256,
  ResourceCreatorHttpResponse CreatedBy,
  DateTimeOffset CreatedAt,
  DateTimeOffset ExpiresAt)
{
  internal static ResourceHttpResponse From(Resource resource, bool withFiles = false) =>
    new(
      resource.Id,
      resource.Name,
      resource.Files.Count,
      withFiles ? resource.Files : null,
      resource.Status,
      resource.Size,
      resource.Sha256,
      new ResourceCreatorHttpResponse(resource.CreatedByKind, resource.CreatedByJobId, resource.CreatedByAttempt, resource.OutputName),
      resource.CreatedAt,
      resource.ExpiresAt);
}

public sealed record ResourcePageHttpResponse(IReadOnlyList<ResourceHttpResponse> Items, Guid? NextAfter);
