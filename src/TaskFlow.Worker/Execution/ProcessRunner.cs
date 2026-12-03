using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Execution;

internal sealed partial class ProcessRunner(
  IOptions<ProcessRunnerOptions> options,
  CgroupSubtree cgroups,
  TimeProvider timeProvider,
  ILogger<ProcessRunner> logger) : IProcessRunner
{
  private const string WrapperScript = """echo $$ > "$1" && exec "$2" -c "$3" """;

  private readonly ProcessRunnerOptions _options = options.Value;

  public async Task<ProcessRunResult> RunAsync(
    ProcessRunRequest request,
    IOutputSink output,
    CancellationToken ct)
  {
    if (!File.Exists(_options.Shell))
    {
      return Failed($"Shell '{_options.Shell}' not found.");
    }

    string workdir = Path.Combine(
      _options.WorkRoot,
      request.JobId.ToString(),
      request.Attempt.ToString(CultureInfo.InvariantCulture));

    JobCgroup? cgroup = null;
    try
    {
      try
      {
        PrepareWorkdir(workdir);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        return Failed($"Cannot prepare workdir '{workdir}': {e.Message}");
      }

      try
      {
        cgroup = cgroups.CreateAttempt(request.JobId, request.Attempt);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException or CgroupUnavailableException)
      {
        return Failed($"Cannot create the attempt cgroup: {e.Message}");
      }

      return await RunInCgroupAsync(request, workdir, cgroup, output, ct);
    }
    finally
    {
      await CleanupAsync(cgroup, workdir);
    }
  }

  private async Task<ProcessRunResult> RunInCgroupAsync(
    ProcessRunRequest request,
    string workdir,
    JobCgroup cgroup,
    IOutputSink output,
    CancellationToken ct)
  {
    using var process = new Process();
    process.StartInfo = CreateStartInfo(request, workdir, cgroup);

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

    Task stdout = PumpAsync(process.StandardOutput, OutputStream.Stdout, output, ct);
    Task stderr = PumpAsync(process.StandardError, OutputStream.Stderr, output, ct);

    await process.WaitForExitAsync(ct);
    int exitCode = process.ExitCode;

    await cgroup.KillAsync(ct);
    if (!await cgroup.WaitUntilEmptyAsync(_options.CgroupDrainTimeout, ct))
    {
      LogNotDrained(request.JobId, request.Attempt, _options.CgroupDrainTimeout);
    }

    try
    {
      await Task.WhenAll(stdout, stderr).WaitAsync(_options.CgroupDrainTimeout, timeProvider, ct);
    }
    catch (TimeoutException)
    {
      LogOutputNotClosed(request.JobId, request.Attempt);
    }

    LogExited(request.JobId, request.Attempt, exitCode);
    return new ProcessRunResult(exitCode == 0 ? JobResult.Succeeded : JobResult.Failed, exitCode, Error: null);
  }

  private ProcessStartInfo CreateStartInfo(ProcessRunRequest request, string workdir, JobCgroup cgroup)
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
    startInfo.ArgumentList.Add(cgroup.ProcsFile); // $1
    startInfo.ArgumentList.Add(_options.Shell); // $2
    startInfo.ArgumentList.Add(request.Command); // $3

    startInfo.Environment.Clear();
    startInfo.Environment["PATH"] = _options.JobPath;
    startInfo.Environment["HOME"] = workdir;
    startInfo.Environment["TASKFLOW_JOB_ID"] = request.JobId.ToString();
    startInfo.Environment["TASKFLOW_ATTEMPT"] = request.Attempt.ToString(CultureInfo.InvariantCulture);

    return startInfo;
  }

  private static void PrepareWorkdir(string workdir)
  {
    if (Directory.Exists(workdir))
    {
      Directory.Delete(workdir, recursive: true);
    }

    Directory.CreateDirectory(workdir);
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
    }
  }

  private async Task CleanupAsync(JobCgroup? cgroup, string workdir)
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

    try
    {
      if (Directory.Exists(workdir))
      {
        Directory.Delete(workdir, recursive: true);
      }
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
      LogCleanupFailed(e, workdir);
    }
  }

  private static ProcessRunResult Failed(string error)
  {
    return new ProcessRunResult(JobResult.Failed, ExitCode: null, error);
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
}
