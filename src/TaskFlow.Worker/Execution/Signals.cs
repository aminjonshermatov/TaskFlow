using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TaskFlow.Worker.Execution;

internal static partial class Signals
{
  private const int SigKill = 9;
  private const int SigTerm = 15;

  private const int Esrch = 3;

  public static bool Terminate(int pid) => Send(pid, SigTerm);

  public static bool Kill(int pid) => Send(pid, SigKill);

  private static bool Send(int pid, int signal)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
    if (SendSignal(pid, signal) == 0)
    {
      return true;
    }

    int errno = Marshal.GetLastPInvokeError();
    return errno == Esrch ? false : throw new Win32Exception(errno);
  }

  [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
  private static partial int SendSignal(int pid, int signal);
}
