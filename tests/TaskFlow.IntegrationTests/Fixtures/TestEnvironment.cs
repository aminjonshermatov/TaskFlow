using System.Runtime.CompilerServices;

namespace TaskFlow.IntegrationTests.Fixtures;

internal static class TestEnvironment
{
  [ModuleInitializer]
  internal static void DisableConfigReload() =>
    Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");
}
