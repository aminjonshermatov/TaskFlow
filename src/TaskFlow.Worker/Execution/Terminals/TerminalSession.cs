using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipelines;

using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Execution.Terminals;

internal sealed class TerminalSession : IAsyncDisposable
{
  private const string JoinedLine = "joined";
  private const string WrapperScript =
    """echo $$ > "$1" && echo joined && exec < "$2" > "$2" 2>&1 && shift 2 && exec "$@" """;

  private static readonly TimeSpan HangupGrace = TimeSpan.FromMilliseconds(300);
  private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(2);

  private readonly Process _process;
  private readonly PseudoTerminal _terminal;
  private readonly SandboxEntrance _entrance;
  private readonly JobCgroup _cgroup;
  private readonly TimeProvider _timeProvider;
  private readonly Lazy<Task> _closing;

  private TerminalSession(
    Process process, PseudoTerminal terminal, SandboxEntrance entrance, JobCgroup cgroup, TimeProvider timeProvider, CancellationToken attemptEnded)
  {
    _process = process;
    _terminal = terminal;
    _entrance = entrance;
    _cgroup = cgroup;
    _timeProvider = timeProvider;
    AttemptEnded = attemptEnded;
    _closing = new Lazy<Task>(CloseAsync);
    Exited = WaitForExitAsync();
  }

  public PipeReader Output => _terminal.Output;

  public Task<int> Exited { get; }

  public CancellationToken AttemptEnded { get; }

  public bool IsClosed => _closing is { IsValueCreated: true, Value.IsCompleted: true };

  public static async Task<TerminalSession> StartAsync(
    TerminalAttempt attempt, SandboxEntrance entrance, ProcessRunnerOptions options, TerminalSize size, TimeProvider timeProvider, CancellationToken attemptEnded, CancellationToken ct)
  {
    var terminal = PseudoTerminal.Open(size);
    var process = new Process { StartInfo = CreateStartInfo(attempt, entrance, options, terminal.SlavePath) };
    try
    {
      process.Start();
      process.StandardInput.Close();
      if (await process.StandardOutput.ReadLineAsync(ct) != JoinedLine)
      {
        throw new TerminalUnavailableException($"The terminal shell did not start: {(await process.StandardError.ReadToEndAsync(ct)).Trim()}");
      }
      terminal.StartReading();
      return new TerminalSession(process, terminal, entrance, attempt.Cgroup, timeProvider, attemptEnded);
    }
    catch (Exception exception)
    {
      await terminal.DisposeAsync();
      if (KillIfStarted(process))
      {
        await process.WaitForExitAsync(CancellationToken.None);
      }
      process.Dispose();
      if (exception is Win32Exception)
      {
        throw new TerminalUnavailableException($"The terminal shell did not start: {exception.Message}", exception);
      }
      throw;
    }
  }

  public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct) => _terminal.WriteAsync(input, ct);

  public void Resize(TerminalSize size) => _terminal.Resize(size);

  public ValueTask DisposeAsync() => new(_closing.Value);

  private static ProcessStartInfo CreateStartInfo(
    TerminalAttempt attempt, SandboxEntrance entrance, ProcessRunnerOptions options, string slavePath)
  {
    var startInfo = new ProcessStartInfo(options.Wrapper)
    {
      UseShellExecute = false,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
    };
    foreach (var argument in (string[])["-c", WrapperScript, "taskflow-terminal", attempt.Cgroup.TerminalProcsFile, slavePath])
    {
      startInfo.ArgumentList.Add(argument);
    }
    foreach (var argument in entrance.Arguments(options.Nsenter, attempt.Workdir))
    {
      startInfo.ArgumentList.Add(argument);
    }
    foreach (var argument in (string[])[options.Setpriv, "--no-new-privs", "--", options.Setsid, "--ctty", "--wait", "--", options.Shell, "-i"])
    {
      startInfo.ArgumentList.Add(argument);
    }

    startInfo.Environment.Clear();
    startInfo.Environment["TERM"] = "xterm-256color";
    startInfo.Environment["LC_CTYPE"] = "C.UTF-8";
    startInfo.Environment["HISTFILE"] = "";
    foreach (var (name, value) in attempt.Environment)
    {
      startInfo.Environment[name] = value;
    }
    return startInfo;
  }

  private async Task<int> WaitForExitAsync()
  {
    await _process.WaitForExitAsync(CancellationToken.None);
    var exitCode = _process.ExitCode;
    _entrance.Dispose();
    _terminal.EndOfOutput();
    return exitCode;
  }

  private async Task CloseAsync()
  {
    await _terminal.DisposeAsync();
    if (!await ExitedWithinAsync(HangupGrace))
    {
      await KillShellAsync();
      if (!await ExitedWithinAsync(KillTimeout))
      {
        KillIfStarted(_process);
      }
    }
    await Exited;
    _process.Dispose();
  }

  private async Task<bool> ExitedWithinAsync(TimeSpan timeout)
  {
    try
    {
      await Exited.WaitAsync(timeout, _timeProvider);
      return true;
    }
    catch (TimeoutException)
    {
      return false;
    }
  }

  private async Task KillShellAsync()
  {
    try
    {
      foreach (var pid in await _cgroup.ReadProcessIdsAsync(CancellationToken.None))
      {
        if (ParentOf(pid) == _process.Id)
        {
          Signals.Kill(pid);
        }
      }
    }
    catch (Exception exception) when (exception is IOException or Win32Exception)
    {
    }
  }

  private static int? ParentOf(int pid)
  {
    try
    {
      var line = File.ReadLines($"/proc/{pid}/status").FirstOrDefault(l => l.StartsWith("PPid:", StringComparison.Ordinal));
      return line is null ? null : int.Parse(line.AsSpan("PPid:".Length), NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture);
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
      return null;
    }
  }

  private static bool KillIfStarted(Process process)
  {
    try
    {
      process.Kill(entireProcessTree: true);
      return true;
    }
    catch (InvalidOperationException)
    {
      return false;
    }
  }
}
