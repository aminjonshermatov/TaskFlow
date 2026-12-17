using System.ComponentModel;
using System.Diagnostics;

using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Execution.Sandbox;

internal sealed partial class SandboxStartupCheck(
  IOptions<ProcessRunnerOptions> options,
  ILogger<SandboxStartupCheck> logger) : IHostedLifecycleService
{
  private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

  public async Task StartingAsync(CancellationToken ct)
  {
    try
    {
      await ProbeAsync(options.Value, ct);
      LogSandboxReady(options.Value.Bwrap);
    }
    catch (SandboxUnavailableException e)
    {
      LogSandboxUnavailable(e.Message);
      throw;
    }
  }

  public static async Task ProbeAsync(ProcessRunnerOptions options, CancellationToken ct)
  {
    string workdir = Path.Combine(options.WorkRoot, $"sandbox-probe-{Guid.CreateVersion7():N}");
    try
    {
      Directory.CreateDirectory(workdir);

      var startInfo = new ProcessStartInfo(options.Bwrap)
      {
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
      };
      foreach (string arg in BwrapArguments.For(options, workdir).Skip(1))
      {
        startInfo.ArgumentList.Add(arg);
      }
      startInfo.ArgumentList.Add(options.Shell);
      startInfo.ArgumentList.Add("-c");
      startInfo.ArgumentList.Add("touch ./probe");
      startInfo.Environment.Clear();
      startInfo.Environment["PATH"] = options.JobPath;

      using var process = Process.Start(startInfo)
        ?? throw new SandboxUnavailableException($"Cannot start '{options.Bwrap}'.");
      process.StandardInput.Close();
      Task<string> stderr = process.StandardError.ReadToEndAsync(ct);
      Task<string> stdout = process.StandardOutput.ReadToEndAsync(ct);

      try
      {
        await process.WaitForExitAsync(ct).WaitAsync(ProbeTimeout, ct);
      }
      catch (TimeoutException)
      {
        throw new SandboxUnavailableException($"'{options.Bwrap}' did not finish the probe within {ProbeTimeout}.");
      }
      finally
      {
        KillIfRunning(process);
      }

      await stdout;
      string error = (await stderr).Trim();
      if (process.ExitCode != 0)
      {
        throw new SandboxUnavailableException(
          $"'{options.Bwrap}' cannot create the sandbox (exit code {process.ExitCode}): {error}");
      }
    }
    catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
    {
      throw new SandboxUnavailableException($"Cannot run '{options.Bwrap}': {e.Message}", e);
    }
    finally
    {
      try
      {
        if (Directory.Exists(workdir))
        {
          Directory.Delete(workdir, recursive: true);
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
      }
    }
  }

  private static void KillIfRunning(Process process)
  {
    try
    {
      if (!process.HasExited)
      {
        process.Kill(entireProcessTree: true);
      }
    }
    catch (InvalidOperationException)
    {
    }
  }

  public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StartedAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StoppingAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

  public Task StoppedAsync(CancellationToken ct) => Task.CompletedTask;

  [LoggerMessage(1, LogLevel.Information, "Sandbox ready: {Bwrap}.")]
  private partial void LogSandboxReady(string bwrap);

  [LoggerMessage(2, LogLevel.Critical, "bwrap sandbox is unavailable, worker will not start: {Reason}")]
  private partial void LogSandboxUnavailable(string reason);
}
