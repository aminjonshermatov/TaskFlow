using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

using Microsoft.OpenApi;

using TaskFlow.Coordinator.Bootstrap;

namespace TaskFlow.UnitTests.Coordinator.Bootstrap;

public sealed class OpenApiEnumsTests
{
  private sealed record Sample(string? Code, string[] Tags, int Count);

  private static JsonTypeInfo SampleInfo => JsonSerializerOptions.Web.GetTypeInfo(typeof(Sample));

  private static OpenApiSchema SampleSchema(IOpenApiSchema? tagItems = null) => new()
  {
    Properties = new Dictionary<string, IOpenApiSchema>
    {
      ["code"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
      ["tags"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = tagItems ?? new OpenApiSchema { Type = JsonSchemaType.String } },
      ["count"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
    },
  };

  private static Dictionary<Type, EnumProperty[]> Table(params EnumProperty[] properties) =>
    new() { [typeof(Sample)] = properties };

  private static List<string?> Values(IOpenApiSchema schema) =>
    [.. schema.Enum!.Select(node => JsonNullSentinel.IsJsonNullSentinel(node) ? null : node.GetValue<string>())];

  [Fact]
  public void Describe_AddsSortedValues_AndNullForNullableProperties()
  {
    var schema = SampleSchema();

    OpenApiEnums.Describe(schema, SampleInfo, Table(new EnumProperty(nameof(Sample.Code), ["b", "a"])));

    Assert.Equal(["a", "b", null], Values(schema.Properties!["code"]));
  }

  [Fact]
  public void Describe_PutsValuesOnArrayItems()
  {
    var schema = SampleSchema();

    OpenApiEnums.Describe(schema, SampleInfo, Table(new EnumProperty(nameof(Sample.Tags), ["x"])));

    var tags = (OpenApiSchema)schema.Properties!["tags"];
    Assert.Null(tags.Enum);
    Assert.Equal(["x"], Values(tags.Items!));
  }

  [Fact]
  public void Describe_IgnoresTypesOutsideTheTable()
  {
    var schema = SampleSchema();

    OpenApiEnums.Describe(schema, SampleInfo, new Dictionary<Type, EnumProperty[]>());

    Assert.All(schema.Properties!.Values, property => Assert.Null(property.Enum));
  }

  [Fact]
  public void Describe_Fails_WhenTheMemberIsNotSerialized()
  {
    var error = Assert.Throws<InvalidOperationException>(() =>
      OpenApiEnums.Describe(SampleSchema(), SampleInfo, Table(new EnumProperty("Renamed", ["x"]))));

    Assert.Contains("Sample.Renamed", error.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void Describe_Fails_WhenTheSchemaHasNoSuchProperty()
  {
    var schema = SampleSchema();
    schema.Properties!.Remove("code");

    Assert.Throws<InvalidOperationException>(() =>
      OpenApiEnums.Describe(schema, SampleInfo, Table(new EnumProperty(nameof(Sample.Code), ["x"]))));
  }

  [Fact]
  public void Describe_Fails_WhenArrayItemsAreAReference()
  {
    var document = new OpenApiDocument();
    var schema = SampleSchema(tagItems: new OpenApiSchemaReference("Tag", document));

    Assert.Throws<InvalidOperationException>(() =>
      OpenApiEnums.Describe(schema, SampleInfo, Table(new EnumProperty(nameof(Sample.Tags), ["x"]))));
  }

  [Fact]
  public void Describe_Fails_ForANonStringProperty()
  {
    Assert.Throws<InvalidOperationException>(() =>
      OpenApiEnums.Describe(SampleSchema(), SampleInfo, Table(new EnumProperty(nameof(Sample.Count), ["x"]))));
  }

  [Fact]
  public void Nodes_UseTheNullSentinel()
  {
    var nodes = OpenApiEnums.Nodes(["a"], nullable: true);

    Assert.True(JsonNullSentinel.IsJsonNullSentinel(nodes[^1]));
    Assert.IsType<JsonValue>(nodes[0], exactMatch: false);
  }
}
