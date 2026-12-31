using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Execution.Pauses;
using TaskFlow.Worker.Execution.Sandbox;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

namespace TaskFlow.Worker.Execution;

internal sealed partial class ProcessRunner(
  IOptions<ProcessRunnerOptions> options,
  CgroupSubtree cgroups,
  IResourceTransfers transfers,
  AttemptTerminals terminals,
  SandboxHolds holds,
  AttemptPauses pauses,
  TimeProvider timeProvider,
  ILogger<ProcessRunner> logger) : IProcessRunner
{
  private const string WrapperScript = """echo $$ > "$1" && shift && exec "$@" """;

  private const string KeeperCommand = "exec sleep infinity";

  private readonly ProcessRunnerOptions _options = options.Value;

  public async Task<ProcessRunResult> RunAsync(
    ProcessRunRequest request,
    IOutputSink output,
    CancellationToken ct,
    CancellationToken kill = default)
  {
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.Timeout, TimeSpan.Zero);

    if (ct.IsCancellationRequested || kill.IsCancellationRequested)
    {
      return Canceled();
    }

    if (!File.Exists(_options.Shell))
    {
      return Failed($"Shell '{_options.Shell}' not found.");
    }

    string workdir = Path.Combine(
      _options.WorkRoot,
      request.JobId.ToString(),
      request.Attempt.ToString(CultureInfo.InvariantCulture));

    var tmpdir = request.Hold is null ? null : workdir + ".tmp";
    var held = false;

    JobCgroup? cgroup = null;
    try
    {
      try
      {
        PrepareDirectory(workdir);
        if (tmpdir is not null)
        {
          PrepareDirectory(tmpdir);
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        return Failed($"Cannot prepare workdir '{workdir}': {e.Message}");
      }

      if (request.HasInputs)
      {
        using var download = CancellationTokenSource.CreateLinkedTokenSource(ct, kill);
        InputsProblem? inputsProblem;
        try
        {
          inputsProblem = await transfers.DownloadInputsAsync(request.Inputs, request.Missing, workdir, download.Token);
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested)
        {
          return Canceled();
        }
        if (inputsProblem is not null)
        {
          return Failed(inputsProblem.Message) with { InputsError = inputsProblem.Message, InputsConflict = inputsProblem.Conflict };
        }
      }

      try
      {
        cgroup = cgroups.CreateAttempt(request.JobId, request.Attempt);
        await cgroup.ApplyAsync(request.Limits, CancellationToken.None);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException or CgroupUnavailableException)
      {
        return Failed($"Cannot set up the attempt cgroup: {e.Message}");
      }

      if (request.BeforeStart is { } beforeStart)
      {
        await beforeStart();
      }

      var result = await RunInCgroupAsync(request, workdir, tmpdir, cgroup, output, ct, kill);
      if (kill.IsCancellationRequested || ct.IsCancellationRequested)
      {
        return result;
      }

      if (request.Outputs.Count > 0)
      {
        await cgroup.KillAsync(CancellationToken.None);
        await cgroup.WaitUntilEmptyAsync(_options.CgroupDrainTimeout, CancellationToken.None);
        result = result with { Outputs = await transfers.UploadOutputsAsync(request.Outputs, workdir, CancellationToken.None) };
      }

      if (request.Hold is { } hold && hold.Results.Contains(result.Result))
      {
        var keeper = CreateStartInfo(request, workdir, tmpdir, cgroup, KeeperCommand);
        var sandbox = await holds.TryHoldAsync(new SandboxToHold(
          request.JobId,
          request.Attempt,
          TimeSpan.FromMinutes(hold.Minutes),
          keeper,
          new TerminalAttempt(request.JobId, request.Attempt, workdir, cgroup, EnvironmentOf(keeper)),
          cgroup,
          () => CleanupAsync(cgroup, workdir, tmpdir)));
        held = sandbox is not null;
        result = result with { Sandbox = sandbox, HoldRefused = !held };
      }
      return result;
    }
    finally
    {
      if (!held)
      {
        await CleanupAsync(cgroup, workdir, tmpdir);
      }
    }
  }

  private async Task<ProcessRunResult> RunInCgroupAsync(
    ProcessRunRequest request,
    string workdir,
    string? tmpdir,
    JobCgroup cgroup,
    IOutputSink output,
    CancellationToken ct,
    CancellationToken kill)
  {
    using var process = new Process();
    process.StartInfo = CreateStartInfo(request, workdir, tmpdir, cgroup, request.Command);

    try
    {
      process.Start();
    }
    catch (Win32Exception e)
    {
      return Failed($"Cannot start '{_options.Wrapper}': {e.Message}");
    }

    LogStarted(request.JobId, request.Attempt, process.Id);

    process.StandardInput.Close();

    await using var attemptTerminals = terminals.Register(new TerminalAttempt(
      request.JobId, request.Attempt, workdir, cgroup, EnvironmentOf(process.StartInfo)));

    using var pumpCts = new CancellationTokenSource();
    Task pumps = Task.WhenAll(
      PumpAsync(process.StandardOutput, OutputStream.Stdout, output, pumpCts.Token),
      PumpAsync(process.StandardError, OutputStream.Stderr, output, pumpCts.Token));

    await using var pause = pauses.Register(request, cgroup);
    using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(ct, pause.TimedOut, kill);

    int? exitCode = null;
    JobResult? stopReason = null;
    try
    {
      await process.WaitForExitAsync(stopCts.Token);
      exitCode = process.ExitCode;
    }
    catch (OperationCanceledException) when (stopCts.IsCancellationRequested)
    {
      if (kill.IsCancellationRequested)
      {
        stopReason = JobResult.Canceled;
        LogKilling(request.JobId, request.Attempt);
      }
      else
      {
        stopReason = pause.TimedOut.IsCancellationRequested ? JobResult.TimedOut : JobResult.Canceled;
        LogStopping(request.JobId, request.Attempt, stopReason.Value);
        await pause.CloseAsync();
        await attemptTerminals.CloseAsync();
        await TerminateAsync(request, cgroup, kill);
      }
    }

    await attemptTerminals.StopOpeningAsync();
    await FinishAsync(request, process, cgroup, pumps, pumpCts);

    if (exitCode is { } code)
    {
      LogExited(request.JobId, request.Attempt, code);
      if (await cgroup.WasKilledByMemoryLimitAsync(CancellationToken.None))
      {
        LogOutOfMemory(request.JobId, request.Attempt, request.Limits.MemoryMiB);
        return new ProcessRunResult(
          JobResult.OutOfMemory, code, $"Out of memory: the kernel killed the attempt, its limit is {request.Limits.MemoryMiB} MiB.");
      }
      return new ProcessRunResult(code == 0 ? JobResult.Succeeded : JobResult.Failed, code, Error: null);
    }

    return stopReason == JobResult.TimedOut
      ? new ProcessRunResult(JobResult.TimedOut, ExitCode: null, $"Timed out after {request.Timeout}.")
      : Canceled();
  }

  private async Task TerminateAsync(ProcessRunRequest request, JobCgroup cgroup, CancellationToken kill)
  {
    try
    {
      foreach (int pid in await cgroup.ReadProcessIdsAsync(CancellationToken.None))
      {
        try
        {
          Signals.Terminate(pid);
        }
        catch (Win32Exception e)
        {
          LogSignalFailed(e, request.JobId, request.Attempt, pid);
        }
      }
    }
    catch (IOException e)
    {
      LogSignalFailed(e, request.JobId, request.Attempt, pid: 0);
    }

    await ThawAsync(cgroup);

    try
    {
      if (!await cgroup.WaitUntilEmptyAsync(_options.KillGrace, kill))
      {
        LogGraceExpired(request.JobId, request.Attempt, _options.KillGrace);
      }
    }
    catch (OperationCanceledException) when (kill.IsCancellationRequested)
    {
      LogKilling(request.JobId, request.Attempt);
    }
  }

  private async Task ThawAsync(JobCgroup cgroup)
  {
    try
    {
      await cgroup.ThawCommandAsync(CancellationToken.None);
    }
    catch (IOException e)
    {
      LogCleanupFailed(e, cgroup.Path);
    }
  }

  private async Task FinishAsync(
    ProcessRunRequest request,
    Process process,
    JobCgroup cgroup,
    Task pumps,
    CancellationTokenSource pumpCts)
  {
    TimeSpan drain = _options.CgroupDrainTimeout;

    try
    {
      await cgroup.KillAsync(CancellationToken.None);
    }
    catch (IOException e)
    {
      LogCleanupFailed(e, cgroup.Path);
    }

    if (!await cgroup.WaitUntilEmptyAsync(drain, CancellationToken.None))
    {
      LogNotDrained(request.JobId, request.Attempt, drain);
    }
    await ThawAsync(cgroup);

    try
    {
      await process.WaitForExitAsync(CancellationToken.None).WaitAsync(drain, timeProvider);
      await pumps.WaitAsync(drain, timeProvider);
    }
    catch (TimeoutException)
    {
      LogOutputNotClosed(request.JobId, request.Attempt);
      await pumpCts.CancelAsync();
    }
  }

  private ProcessStartInfo CreateStartInfo(
    ProcessRunRequest request, string workdir, string? tmpdir, JobCgroup cgroup, string command)
  {
    var startInfo = new ProcessStartInfo(_options.Wrapper)
    {
      UseShellExecute = false,
      WorkingDirectory = workdir,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };

    startInfo.ArgumentList.Add("-c");
    startInfo.ArgumentList.Add(WrapperScript);
    startInfo.ArgumentList.Add("taskflow-wrapper"); // $0
    startInfo.ArgumentList.Add(cgroup.ProcsFile); // $1, then exec "$@"
    foreach (string arg in BwrapArguments.For(_options, workdir, ReadOnlyPaths(request, workdir), tmpdir))
    {
      startInfo.ArgumentList.Add(arg);
    }
    startInfo.ArgumentList.Add(_options.Shell);
    startInfo.ArgumentList.Add("-c");
    startInfo.ArgumentList.Add(command);

    startInfo.Environment.Clear();
    startInfo.Environment["PATH"] = _options.JobPath;
    startInfo.Environment["HOME"] = workdir;
    startInfo.Environment["TASKFLOW_JOB_ID"] = request.JobId.ToString();
    startInfo.Environment["TASKFLOW_ATTEMPT"] = request.Attempt.ToString(CultureInfo.InvariantCulture);
    foreach (var (name, value) in request.Params)
    {
      if (JobParams.IsValidName(name) && JobParams.IsValidValue(value))
      {
        startInfo.Environment[JobParams.EnvironmentPrefix + name] = value;
      }
      else
      {
        LogParamDropped(request.JobId, request.Attempt, name);
      }
    }
    if (request.HasInputs)
    {
      startInfo.Environment["TASKFLOW_INPUTS"] = Path.Combine(workdir, ResourceTransfers.InputsManifest);
    }

    return startInfo;
  }

  private static Dictionary<string, string> EnvironmentOf(ProcessStartInfo startInfo) =>
    startInfo.Environment.ToDictionary(entry => entry.Key, entry => entry.Value ?? "", StringComparer.Ordinal);

  private static IReadOnlyList<string> ReadOnlyPaths(ProcessRunRequest request, string workdir) =>
    !request.HasInputs
      ? []
      : [.. request.Inputs.Select(input => Path.Combine(workdir, input.Path)).Distinct(StringComparer.Ordinal),
         Path.GetDirectoryName(Path.Combine(workdir, ResourceTransfers.InputsManifest))!];

  private static void PrepareDirectory(string path)
  {
    if (Directory.Exists(path))
    {
      Directory.Delete(path, recursive: true);
    }

    Directory.CreateDirectory(path);
  }

  private async Task PumpAsync(
    StreamReader reader,
    OutputStream stream,
    IOutputSink output,
    CancellationToken ct)
  {
    try
    {
      await LineReader.ReadLinesAsync(
        reader.BaseStream,
        _options.MaxLineBytes,
        (line, token) => output.WriteLineAsync(stream, line, token),
        ct);
    }
    catch (Exception e) when (e is ObjectDisposedException or IOException)
    {
      // Pipe closed under us (Process disposed after a drain timeout).
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Abandoned by FinishAsync.
    }
  }

  private async Task CleanupAsync(JobCgroup? cgroup, string workdir, string? tmpdir)
  {
    if (cgroup is not null)
    {
      try
      {
        await cgroup.KillAsync(CancellationToken.None);
        if (await cgroup.WaitUntilEmptyAsync(_options.CgroupDrainTimeout, CancellationToken.None))
        {
          cgroup.Delete();
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        LogCleanupFailed(e, cgroup.Path);
      }
    }

    foreach (var path in tmpdir is null ? (string[])[workdir] : [workdir, tmpdir])
    {
      try
      {
        if (Directory.Exists(path))
        {
          Directory.Delete(path, recursive: true);
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        LogCleanupFailed(e, path);
      }
    }
  }

  private static ProcessRunResult Failed(string error)
  {
    return new ProcessRunResult(JobResult.Failed, ExitCode: null, error);
  }

  private static ProcessRunResult Canceled()
  {
    return new ProcessRunResult(JobResult.Canceled, ExitCode: null, "Canceled.");
  }

  [LoggerMessage(1, LogLevel.Information, "Job {JobId} attempt {Attempt} started, pid {Pid}.")]
  private partial void LogStarted(Guid jobId, int attempt, int pid);

  [LoggerMessage(2, LogLevel.Information, "Job {JobId} attempt {Attempt} exited with code {ExitCode}.")]
  private partial void LogExited(Guid jobId, int attempt, int exitCode);

  [LoggerMessage(3, LogLevel.Warning, "Job {JobId} attempt {Attempt}: cgroup still populated {Timeout} after cgroup.kill.")]
  private partial void LogNotDrained(Guid jobId, int attempt, TimeSpan timeout);

  [LoggerMessage(4, LogLevel.Warning, "Job {JobId} attempt {Attempt}: output pipes not closed; abandoning them.")]
  private partial void LogOutputNotClosed(Guid jobId, int attempt);

  [LoggerMessage(5, LogLevel.Warning, "Cannot clean up {Path}.")]
  private partial void LogCleanupFailed(Exception exception, string path);

  [LoggerMessage(6, LogLevel.Information, "Job {JobId} attempt {Attempt}: stopping ({Reason}), SIGTERM to all processes.")]
  private partial void LogStopping(Guid jobId, int attempt, JobResult reason);

  [LoggerMessage(7, LogLevel.Warning, "Job {JobId} attempt {Attempt}: cannot send SIGTERM to pid {Pid}.")]
  private partial void LogSignalFailed(Exception exception, Guid jobId, int attempt, int pid);

  [LoggerMessage(8, LogLevel.Information, "Job {JobId} attempt {Attempt}: still running after {Grace} grace, killing.")]
  private partial void LogGraceExpired(Guid jobId, int attempt, TimeSpan grace);

  [LoggerMessage(10, LogLevel.Warning, "Job {JobId} attempt {Attempt}: parameter '{Name}' is not passed to the command, its name or value is not valid.")]
  private partial void LogParamDropped(Guid jobId, int attempt, string name);

  [LoggerMessage(11, LogLevel.Warning, "Job {JobId} attempt {Attempt}: killed by the kernel, the memory limit is {MemoryMiB} MiB.")]
  private partial void LogOutOfMemory(Guid jobId, int attempt, int memoryMiB);

  [LoggerMessage(9, LogLevel.Warning, "Job {JobId} attempt {Attempt}: killing immediately without SIGTERM or grace.")]
  private partial void LogKilling(Guid jobId, int attempt);
}
