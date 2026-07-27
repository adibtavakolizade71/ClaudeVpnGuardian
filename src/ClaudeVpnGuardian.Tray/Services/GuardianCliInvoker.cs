using System.Diagnostics;

namespace ClaudeVpnGuardian.Tray.Services;

public sealed record CliInvocationResult(bool Launched, int ExitCode, string StdOut, string StdErr);

/// <summary>
/// The ONLY way the Tray app triggers a protection-affecting action: launching
/// ClaudeVpnGuardian.exe itself with a recovery/diagnostic CLI flag as a child
/// process. All actual DNS/firewall/IPv6 mutation logic lives in that executable
/// (the same guard services the Windows Service uses) - the Tray never implements
/// any of it directly, exactly as required. This class only shells out and reports
/// what happened.
/// </summary>
public static class GuardianCliInvoker
{
    /// <summary>
    /// Runs a CLI mode non-elevated, capturing stdout/stderr. Suitable for read-only
    /// operations that don't strictly require elevation to produce a useful result
    /// (the process itself still degrades gracefully and reports "not elevated" in
    /// its own checks if relevant).
    /// </summary>
    public static async Task<CliInvocationResult> RunAsync(string arguments, TimeSpan timeout)
    {
        var exePath = GuardianLocator.FindExecutablePath();
        if (exePath is null)
        {
            return new CliInvocationResult(false, -1, string.Empty, "ClaudeVpnGuardian.exe could not be located.");
        }

        var psi = new ProcessStartInfo(exePath, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdOutTask = process.StandardOutput.ReadToEndAsync();
        var stdErrTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
            return new CliInvocationResult(true, -1, string.Empty, $"Timed out after {timeout.TotalSeconds:0}s");
        }

        return new CliInvocationResult(true, process.ExitCode, await stdOutTask, await stdErrTask);
    }

    /// <summary>
    /// Runs a CLI mode elevated (UAC prompt via Verb=runas). Windows does not allow
    /// redirecting stdout/stderr for a ShellExecute-launched elevated process, so only
    /// the exit code is available here - callers that need structured output from an
    /// elevated run (e.g. diagnostics) read the corresponding file the CLI mode also
    /// writes (see Program.cs's --diagnostics handling).
    /// </summary>
    public static async Task<CliInvocationResult> RunElevatedAsync(string arguments, TimeSpan timeout)
    {
        var exePath = GuardianLocator.FindExecutablePath();
        if (exePath is null)
        {
            return new CliInvocationResult(false, -1, string.Empty, "ClaudeVpnGuardian.exe could not be located.");
        }

        var psi = new ProcessStartInfo(exePath, arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return new CliInvocationResult(false, -1, string.Empty, "Failed to start the elevated process.");
            }

            using var cts = new CancellationTokenSource(timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                return new CliInvocationResult(true, -1, string.Empty, $"Timed out after {timeout.TotalSeconds:0}s");
            }

            return new CliInvocationResult(true, process.ExitCode, string.Empty, string.Empty);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED - user declined the UAC prompt.
            return new CliInvocationResult(false, -1, string.Empty, "The UAC elevation prompt was cancelled by the user.");
        }
    }
}
