using System.ComponentModel;
using System.Globalization;

using Microsoft.Win32.SafeHandles;

using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Execution.Terminals;

internal sealed class SandboxEntrance : IDisposable
{
  public const int CommandPid = 2;

  private readonly int _pid;
  private readonly SafeFileHandle _outerUserNamespace;
  private readonly bool _nestedUserNamespace;

  private SandboxEntrance(int pid, SafeFileHandle outerUserNamespace, bool nestedUserNamespace)
  {
    _pid = pid;
    _outerUserNamespace = outerUserNamespace;
    _nestedUserNamespace = nestedUserNamespace;
  }

  public static async Task<SandboxEntrance?> FindAsync(JobCgroup cgroup, CancellationToken ct)
  {
    foreach (var pid in await cgroup.ReadProcessIdsAsync(ct))
    {
      if (IsCommand(pid))
      {
        try
        {
          return Open(pid);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
          return null;
        }
      }
    }
    return null;
  }

  public IReadOnlyList<string> Arguments(string nsenter, string workdir)
  {
    List<string> arguments =
    [
      nsenter,
      $"--user=/proc/{Environment.ProcessId}/fd/{_outerUserNamespace.DangerousGetHandle()}",
      $"--mount=/proc/{_pid}/ns/mnt",
      $"--pid=/proc/{_pid}/ns/pid",
      "--preserve-credentials",
      $"--wdns={workdir}",
      "--",
    ];
    if (_nestedUserNamespace)
    {
      arguments.AddRange([nsenter, $"--user=/proc/{CommandPid}/ns/user", "--preserve-credentials", "--"]);
    }
    return arguments;
  }

  public void Dispose() => _outerUserNamespace.Dispose();

  private static SandboxEntrance Open(int pid)
  {
    using var pidNamespace = File.OpenHandle($"/proc/{pid}/ns/pid");
    var owner = TerminalNative.OpenOwnerUserNamespace(pidNamespace);
    try
    {
      var ownerLink = File.ResolveLinkTarget($"/proc/self/fd/{owner.DangerousGetHandle()}", returnFinalTarget: false)?.Name;
      var commandLink = File.ResolveLinkTarget($"/proc/{pid}/ns/user", returnFinalTarget: false)?.Name;
      return new SandboxEntrance(pid, owner, ownerLink != commandLink);
    }
    catch
    {
      owner.Dispose();
      throw;
    }
  }

  private static bool IsCommand(int pid)
  {
    try
    {
      foreach (var line in File.ReadLines($"/proc/{pid}/status"))
      {
        if (line.StartsWith("NSpid:", StringComparison.Ordinal))
        {
          var pids = line["NSpid:".Length..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
          return pids.Length == 2 && pids[1] == CommandPid.ToString(CultureInfo.InvariantCulture);
        }
      }
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
    }
    return false;
  }
}
