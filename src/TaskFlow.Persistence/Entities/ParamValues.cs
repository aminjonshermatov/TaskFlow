using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TaskFlow.Persistence.Entities;

internal static class ParamValues
{
  private static readonly ValueConverter<Dictionary<string, string>, string> Converter = new(
    values => JsonSerializer.Serialize(values, (JsonSerializerOptions?)null),
    json => JsonSerializer.Deserialize<Dictionary<string, string>>(json, (JsonSerializerOptions?)null) ?? new Dictionary<string, string>());

  private static readonly ValueComparer<Dictionary<string, string>> Comparer = new(
    (left, right) => left!.Count == right!.Count && !left.Except(right).Any(),
    values => values.Aggregate(0, (hash, pair) => hash ^ HashCode.Combine(pair.Key, pair.Value)),
    values => new Dictionary<string, string>(values, StringComparer.Ordinal));

  public static PropertyBuilder<Dictionary<string, string>> AsParamValues(this PropertyBuilder<Dictionary<string, string>> property) =>
    property
      .HasConversion(Converter, Comparer)
      .HasColumnType("jsonb")
      .HasDefaultValueSql("'{}'::jsonb");
}
