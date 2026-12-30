using TaskFlow.Coordinator.Templates;
using TaskFlow.Coordinator.Templates.Http;

namespace TaskFlow.UnitTests.Coordinator.Templates;

public sealed class TemplateParametersTests
{
  private static readonly TemplateParamHttpRequest[] Declared =
  [
    new("env", Required: true),
    new("branch", Default: "main"),
    new("tag"),
  ];

  [Fact]
  public void Supplied_values_win_defaults_fill_in_and_optional_ones_stay_unset()
  {
    var errors = new Dictionary<string, string[]>();

    var resolved = TemplateParameters.Resolve(Declared, new Dictionary<string, string> { ["env"] = "prod" }, "Params", errors);

    Assert.Empty(errors);
    Assert.Equal(new Dictionary<string, string> { ["env"] = "prod", ["branch"] = "main" }, resolved);
  }

  [Fact]
  public void Missing_required_unknown_and_too_long_values_are_reported_per_parameter()
  {
    var errors = new Dictionary<string, string[]>();
    var given = new Dictionary<string, string> { ["color"] = "red", ["branch"] = new string('x', 1001) };

    var resolved = TemplateParameters.Resolve(Declared, given, "Template.Params", errors);

    Assert.Null(resolved);
    Assert.Equal(["Template.Params.branch", "Template.Params.color", "Template.Params.env"], errors.Keys.Order(StringComparer.Ordinal));
  }

  [Theory]
  [InlineData("Env", "Params[0].Name")]
  [InlineData("1st", "Params[0].Name")]
  [InlineData("a_very_long_parameter_name_over_32", "Params[0].Name")]
  public void Declarations_need_lowercase_names(string name, string key)
  {
    var errors = new Dictionary<string, string[]>();

    TemplateParameters.ValidateDeclarations([new TemplateParamHttpRequest(name)], errors);

    Assert.Equal([key], errors.Keys);
  }

  [Fact]
  public void Declarations_refuse_duplicates_and_a_default_on_a_required_parameter()
  {
    var errors = new Dictionary<string, string[]>();

    TemplateParameters.ValidateDeclarations(
      [new TemplateParamHttpRequest("env"), new TemplateParamHttpRequest("env"), new TemplateParamHttpRequest("x", Default: "1", Required: true)],
      errors);

    Assert.Equal(["Params[1].Name", "Params[2].Required"], errors.Keys.Order(StringComparer.Ordinal));
  }
}
