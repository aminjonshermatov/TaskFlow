namespace TaskFlow.Worker.Execution.Sandbox;

internal static class BwrapArguments
{
  public static IReadOnlyList<string> For(ProcessRunnerOptions options, string workdir, IReadOnlyList<string>? readOnly = null, string? tmpdir = null)
  {
    string workRoot = Path.GetFullPath(options.WorkRoot);
    workdir = Path.GetFullPath(workdir);

    List<string> argv =
    [
      options.Bwrap,
      "--ro-bind", "/", "/",
      "--dev", "/dev",
      "--proc", "/proc",
      .. tmpdir is null ? (string[])["--tmpfs", "/tmp"] : ["--bind", Path.GetFullPath(tmpdir), "/tmp"],
      "--tmpfs", workRoot,
      "--bind", workdir, workdir,
      "--remount-ro", workRoot,
    ];

    foreach (string path in readOnly ?? [])
    {
      var full = Path.GetFullPath(path);
      argv.AddRange(["--ro-bind", full, full]);
    }

    foreach (string hidden in options.SandboxHiddenPaths)
    {
      if (Directory.Exists(hidden))
      {
        argv.AddRange(["--tmpfs", hidden]);
      }
    }

    argv.AddRange(["--chdir", workdir, "--unshare-pid"]);
    return argv;
  }
}
