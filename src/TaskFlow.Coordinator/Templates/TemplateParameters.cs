using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Templates.Http;

namespace TaskFlow.Coordinator.Templates;

public static class TemplateParameters
{
  public const int DescriptionMaxLength = 500;

  public static void ValidateDeclarations(IReadOnlyList<TemplateParamHttpRequest>? declared, Dictionary<string, string[]> errors)
  {
    ArgumentNullException.ThrowIfNull(errors);
    var list = declared ?? [];
    if (list.Count > JobParams.MaxParams)
    {
      errors["Params"] = [$"A template version declares at most {JobParams.MaxParams} parameters."];
      return;
    }

    var names = new HashSet<string>(StringComparer.Ordinal);
    for (var i = 0; i < list.Count; i++)
    {
      var param = list[i];
      if (param is null)
      {
        errors[$"Params[{i}]"] = ["A parameter must be an object, not null."];
        continue;
      }
      if (!JobParams.IsValidName(param.Name))
      {
        errors[$"Params[{i}].Name"] = [$"Name must match [a-z][a-z0-9_]{{0,{JobParams.NameMaxLength - 1}}}."];
      }
      else if (!names.Add(param.Name))
      {
        errors[$"Params[{i}].Name"] = [$"Duplicate parameter '{param.Name}'."];
      }
      if (param.Description is { Length: > DescriptionMaxLength })
      {
        errors[$"Params[{i}].Description"] = [$"Description must be at most {DescriptionMaxLength} characters."];
      }
      if (param.Default is { } value && !JobParams.IsValidValue(value))
      {
        errors[$"Params[{i}].Default"] = [ValueError];
      }
      if (param.Required && param.Default is not null)
      {
        errors[$"Params[{i}].Required"] = ["A required parameter has no default."];
      }
    }
  }

  public static Dictionary<string, string>? Resolve(
    IReadOnlyList<TemplateParamHttpRequest> declared,
    IReadOnlyDictionary<string, string>? given,
    string prefix,
    Dictionary<string, string[]> errors)
  {
    ArgumentNullException.ThrowIfNull(declared);
    ArgumentNullException.ThrowIfNull(errors);
    var supplied = given ?? new Dictionary<string, string>();
    var byName = declared.ToDictionary(param => param.Name, StringComparer.Ordinal);
    var before = errors.Count;

    foreach (var (name, value) in supplied)
    {
      if (!byName.ContainsKey(name))
      {
        errors[$"{prefix}.{name}"] = [$"The template declares no parameter '{name}'."];
      }
      else if (!JobParams.IsValidValue(value))
      {
        errors[$"{prefix}.{name}"] = [ValueError];
      }
    }

    var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var param in declared)
    {
      if (supplied.TryGetValue(param.Name, out var value))
      {
        resolved[param.Name] = value;
      }
      else if (param.Default is { } fallback)
      {
        resolved[param.Name] = fallback;
      }
      else if (param.Required)
      {
        errors[$"{prefix}.{param.Name}"] = [$"Parameter '{param.Name}' is required."];
      }
    }

    return errors.Count == before ? resolved : null;
  }

  private static string ValueError => $"A value is at most {JobParams.ValueMaxLength} characters without NUL.";
}
