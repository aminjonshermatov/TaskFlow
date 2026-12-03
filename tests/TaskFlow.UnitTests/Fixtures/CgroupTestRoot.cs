using System.Diagnostics;

namespace TaskFlow.UnitTests.Fixtures;

internal sealed class CgroupTestRoot(string path) : IAsyncDisposable
{

  public string Path { get; } = path;

  public static CgroupTestRoot Create()
  {
    string path = System.IO.Path.Combine(CgroupEnvironment.OwnCgroupPath, $"taskflow-test-{Guid.CreateVersion7():N}");
    Directory.CreateDirectory(path);
    return new CgroupTestRoot(path);
  }

  public static async Task<Process> StartInCgroupAsync(string procsFile, string command, CancellationToken ct)
  {
    var startInfo = new ProcessStartInfo("/bin/sh")
    {
      UseShellExecute = false,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    startInfo.ArgumentList.Add("-c");
    startInfo.ArgumentList.Add("""echo $$ > "$1" && exec /bin/sh -c "$2" """);
    startInfo.ArgumentList.Add("wrapper"); // $0
    startInfo.ArgumentList.Add(procsFile); // $1
    startInfo.ArgumentList.Add(command); // $2

    var process = Process.Start(startInfo) ?? throw new InvalidOperationException("sh did not start.");

    string pid = process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(5));
    while (!(await File.ReadAllLinesAsync(procsFile, timeout.Token)).Contains(pid))
    {
      await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
    }

    return process;
  }

  public async ValueTask DisposeAsync()
  {
    if (!Directory.Exists(Path))
    {
      return;
    }

    await File.WriteAllTextAsync(System.IO.Path.Combine(Path, "cgroup.kill"), "1");

    foreach (string dir in Directory.EnumerateDirectories(Path, "*", SearchOption.AllDirectories)
               .OrderByDescending(d => d.Length)
               .Append(Path))
    {
      for (int i = 0; i < 100; i++)
      {
        try
        {
          Directory.Delete(dir, recursive: false);
          break;
        }
        catch (IOException) when (i < 99)
        {
          await Task.Delay(TimeSpan.FromMilliseconds(20));
        }
      }
    }
  }
}
