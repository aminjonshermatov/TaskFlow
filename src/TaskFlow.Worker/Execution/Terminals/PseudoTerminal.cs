using System.ComponentModel;
using System.IO.Pipelines;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace TaskFlow.Worker.Execution.Terminals;

internal sealed class PseudoTerminal : IAsyncDisposable
{
  private const int ReadSize = 4096;
  private const int MaxBufferedOutput = 64 * 1024;
  private const int MaxOutputAfterExit = 256 * 1024;

  private static readonly TimeSpan WriteRetryDelay = TimeSpan.FromMilliseconds(10);

  private readonly SafeFileHandle _master;
  private readonly SafeFileHandle _wake;
  private readonly Pipe _output = new(new PipeOptions(
    pauseWriterThreshold: MaxBufferedOutput, resumeWriterThreshold: MaxBufferedOutput / 2, useSynchronizationContext: false));
  private readonly TaskCompletionSource _readerStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly CancellationTokenSource _closing = new();
  private readonly Thread _reader;
  private int _disposed;

  private PseudoTerminal(SafeFileHandle master, SafeFileHandle wake, string slavePath)
  {
    _master = master;
    _wake = wake;
    SlavePath = slavePath;
    _reader = new Thread(ReadLoop) { IsBackground = true, Name = "terminal-reader" };
  }

  public string SlavePath { get; }

  public PipeReader Output => _output.Reader;

  public static PseudoTerminal Open(TerminalSize size)
  {
    var master = TerminalNative.OpenMaster();
    try
    {
      var slavePath = TerminalNative.UnlockSlave(master);
      TerminalNative.Resize(master, size);
      return new PseudoTerminal(master, TerminalNative.CreateEvent(), slavePath);
    }
    catch
    {
      master.Dispose();
      throw;
    }
  }

  public void StartReading() => _reader.Start();

  public void Resize(TerminalSize size) => TerminalNative.Resize(_master, size);

  public async ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
  {
    while (!input.IsEmpty)
    {
      ct.ThrowIfCancellationRequested();
      var written = TerminalNative.Write(_master, input.Span, (nuint)input.Length);
      if (written >= 0)
      {
        input = input[(int)written..];
        continue;
      }

      var error = Marshal.GetLastPInvokeError();
      if (error == TerminalNative.Eagain)
      {
        await Task.Delay(WriteRetryDelay, ct);
      }
      else if (error != TerminalNative.Eintr)
      {
        throw new IOException("The terminal does not accept input.", new Win32Exception(error));
      }
    }
  }

  public void EndOfOutput()
  {
    try
    {
      _ = TerminalNative.Write(_wake, BitConverter.GetBytes(1UL), sizeof(ulong));
    }
    catch (ObjectDisposedException)
    {
    }
  }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) == 1)
    {
      return;
    }

    await _closing.CancelAsync();
    if (_reader.ThreadState.HasFlag(ThreadState.Unstarted))
    {
      await _output.Writer.CompleteAsync();
    }
    else
    {
      EndOfOutput();
      await _readerStopped.Task;
    }
    _master.Dispose();
    _wake.Dispose();
    _closing.Dispose();
  }

  private void ReadLoop()
  {
    Exception? failure = null;
    try
    {
      var left = long.MaxValue;
      while (left > 0 && WaitForOutput(out var ending))
      {
        if (ending)
        {
          left = Math.Min(left, MaxOutputAfterExit);
        }

        var read = TerminalNative.Read(_master, _output.Writer.GetSpan(ReadSize), ReadSize);
        if (read < 0)
        {
          var error = Marshal.GetLastPInvokeError();
          if (error is TerminalNative.Eagain or TerminalNative.Eintr)
          {
            continue;
          }
          if (error != TerminalNative.Eio)
          {
            failure = new IOException("Reading the terminal failed.", new Win32Exception(error));
          }
          break;
        }
        if (read == 0)
        {
          break;
        }

        _output.Writer.Advance((int)read);
        left -= read;
        var flushed = _output.Writer.FlushAsync(_closing.Token).AsTask().GetAwaiter().GetResult();
        if (flushed.IsCompleted)
        {
          break;
        }
      }
    }
    catch (OperationCanceledException)
    {
    }
    catch (Win32Exception exception)
    {
      failure = exception;
    }
    finally
    {
      _output.Writer.Complete(failure);
      _readerStopped.SetResult();
    }
  }

  private bool WaitForOutput(out bool ending)
  {
    Span<TerminalNative.PollDescriptor> descriptors =
    [
      new() { Descriptor = (int)_master.DangerousGetHandle(), Events = TerminalNative.PollIn },
      new() { Descriptor = (int)_wake.DangerousGetHandle(), Events = TerminalNative.PollIn },
    ];
    while (TerminalNative.Poll(descriptors, (nuint)descriptors.Length, timeoutMilliseconds: -1) < 0)
    {
      var error = Marshal.GetLastPInvokeError();
      if (error != TerminalNative.Eintr)
      {
        throw new Win32Exception(error);
      }
    }
    ending = descriptors[1].ReturnedEvents != 0;
    return !_closing.IsCancellationRequested && descriptors[0].ReturnedEvents != 0;
  }
}
