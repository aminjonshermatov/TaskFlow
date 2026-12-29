using TaskFlow.Contracts.Resources;

namespace TaskFlow.UnitTests.Contracts;

public sealed class ResourceFilesTests
{
  [Theory]
  [InlineData(new[] { "inputs/a.txt", "inputs/site/index.html", "cfg/app.yaml" }, null)]
  [InlineData(new[] { "inputs/a.txt", "inputs/a.txt" }, "inputs/a.txt")]
  [InlineData(new[] { "inputs/x", "inputs/x/y" }, "inputs/x")]
  [InlineData(new[] { "inputs/x/y/z", "inputs/x" }, "inputs/x")]
  [InlineData(new[] { "inputs/ab", "inputs/a/b" }, null)]
  public void Finds_the_same_file_twice_or_a_file_where_a_directory_is(string[] paths, string? conflict)
  {
    Assert.Equal(conflict, ResourceFiles.FirstConflict(paths));
  }
}
