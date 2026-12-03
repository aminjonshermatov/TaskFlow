using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TaskFlow.Worker.Execution;

internal static partial class Signals
{
  private const int SigTerm = 15;

  private const int Esrch = 3;

  public static bool Terminate(int pid)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
    if (Kill(pid, SigTerm) == 0)
    {
      return true;
    }

    int errno = Marshal.GetLastPInvokeError();
    return errno == Esrch ? false : throw new Win32Exception(errno);
  }

  [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
  private static partial int Kill(int pid, int signal);
}
