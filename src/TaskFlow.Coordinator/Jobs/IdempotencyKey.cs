using System.Diagnostics.CodeAnalysis;

namespace TaskFlow.Coordinator.Jobs;

public readonly record struct IdempotencyKey
{
  public const int MaxLength = 128;

  public string Value { get; private init; }

  public static bool TryParse(
    string? raw,
    out IdempotencyKey result,
    [NotNullWhen(false)] out string? error)
  {
    result = default;

    if (string.IsNullOrEmpty(raw))
    {
      error = "Idempotency-Key must not be empty.";
      return false;
    }

    if (raw.Length > MaxLength)
    {
      error = $"Idempotency-Key must be at most {MaxLength} characters.";
      return false;
    }

    if (raw.AsSpan().ContainsAnyExceptInRange('\x21', '\x7E'))
    {
      error = "Idempotency-Key must contain only visible ASCII characters.";
      return false;
    }

    error = null;
    result = new IdempotencyKey
    {
      Value = raw
    };
    return true;
  }

  public override string ToString() => Value;
}
