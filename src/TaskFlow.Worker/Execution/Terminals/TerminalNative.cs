using System.ComponentModel;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace TaskFlow.Worker.Execution.Terminals;

internal static partial class TerminalNative
{
  public const int Eintr = 4;
  public const int Eio = 5;
  public const int Eagain = 11;

  public const short PollIn = 0x1;

  private const int OpenReadWrite = 0x2;
  private const int OpenNoControllingTty = 0x100;
  private const int OpenNonBlocking = 0x800;
  private const int OpenCloseOnExec = 0x80000;
  private const int EventNonBlocking = 0x800;
  private const int EventCloseOnExec = 0x80000;
  private const nuint SetWindowSize = 0x5414;
  private const nuint GetOwnerUserNamespace = 0xb701;

  [StructLayout(LayoutKind.Sequential)]
  public struct PollDescriptor
  {
    public int Descriptor;
    public short Events;
    public short ReturnedEvents;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct WindowSize
  {
    public ushort Rows;
    public ushort Columns;
    public ushort PixelWidth;
    public ushort PixelHeight;
  }

  public static SafeFileHandle OpenMaster() =>
    Checked(PosixOpenPt(OpenReadWrite | OpenNoControllingTty | OpenNonBlocking | OpenCloseOnExec));

  public static string UnlockSlave(SafeFileHandle master)
  {
    ThrowIfFailed(GrantPt(master));
    ThrowIfFailed(UnlockPt(master));
    Span<byte> name = stackalloc byte[128];
    var error = PtsName(master, name, (nuint)name.Length);
    return error == 0 ? System.Text.Encoding.UTF8.GetString(name[..name.IndexOf((byte)0)]) : throw new Win32Exception(error);
  }

  public static void Resize(SafeFileHandle master, TerminalSize size)
  {
    var window = new WindowSize { Columns = size.Columns, Rows = size.Rows };
    ThrowIfFailed(IoctlWindow(master, SetWindowSize, in window));
  }

  public static SafeFileHandle OpenOwnerUserNamespace(SafeFileHandle namespaceHandle) =>
    Checked(IoctlNamespace(namespaceHandle, GetOwnerUserNamespace));

  public static SafeFileHandle CreateEvent() => Checked(EventFd(0, EventNonBlocking | EventCloseOnExec));

  [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
  public static partial nint Read(SafeFileHandle handle, Span<byte> buffer, nuint count);

  [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
  public static partial nint Write(SafeFileHandle handle, ReadOnlySpan<byte> buffer, nuint count);

  [LibraryImport("libc", EntryPoint = "poll", SetLastError = true)]
  public static partial int Poll(Span<PollDescriptor> descriptors, nuint count, int timeoutMilliseconds);

  private static SafeFileHandle Checked(SafeFileHandle handle)
  {
    if (!handle.IsInvalid)
    {
      return handle;
    }
    var error = Marshal.GetLastPInvokeError();
    handle.Dispose();
    throw new Win32Exception(error);
  }

  private static void ThrowIfFailed(int result)
  {
    if (result != 0)
    {
      throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
  }

  [LibraryImport("libc", EntryPoint = "posix_openpt", SetLastError = true)]
  private static partial SafeFileHandle PosixOpenPt(int flags);

  [LibraryImport("libc", EntryPoint = "grantpt", SetLastError = true)]
  private static partial int GrantPt(SafeFileHandle master);

  [LibraryImport("libc", EntryPoint = "unlockpt", SetLastError = true)]
  private static partial int UnlockPt(SafeFileHandle master);

  [LibraryImport("libc", EntryPoint = "ptsname_r")]
  private static partial int PtsName(SafeFileHandle master, Span<byte> name, nuint length);

  [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
  private static partial int IoctlWindow(SafeFileHandle handle, nuint request, in WindowSize size);

  [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
  private static partial SafeFileHandle IoctlNamespace(SafeFileHandle handle, nuint request);

  [LibraryImport("libc", EntryPoint = "eventfd", SetLastError = true)]
  private static partial SafeFileHandle EventFd(uint initial, int flags);
}
