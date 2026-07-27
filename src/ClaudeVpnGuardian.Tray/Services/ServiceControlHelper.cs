using System.Diagnostics;
using System.ServiceProcess;

namespace ClaudeVpnGuardian.Tray.Services;

/// <summary>
/// Thin wrapper around Windows's own service control (ServiceController for
/// read-only status queries, `sc.exe` shelled elevated for start/stop/restart). This
/// is service *management*, not protection logic - it never decides whether the VPN
/// is healthy or whether to lock anything down, it only starts/stops the process that
/// does.
/// </summary>
public static class ServiceControlHelper
{
    private const string ServiceName = "ClaudeVpnGuardian";

    public static ServiceControllerStatus? GetStatus()
    {
        try
        {
            using var controller = new ServiceController(ServiceName);
            return controller.Status;
        }
        catch
        {
            return null; // not installed, or inaccessible
        }
    }

    public static bool IsInstalled()
    {
        try
        {
            using var controller = new ServiceController(ServiceName);
            _ = controller.Status;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> RestartAsync()
    {
        return await RunElevatedScScriptAsync("stop", "start");
    }

    public static async Task<bool> StartAsync()
    {
        return await RunElevatedScScriptAsync("start");
    }

    public static async Task<bool> StopAsync()
    {
        return await RunElevatedScScriptAsync("stop");
    }

    private static async Task<bool> RunElevatedScScriptAsync(params string[] scVerbs)
    {
        // A single elevated PowerShell invocation issuing the requested sc.exe verbs
        // in sequence, so only one UAC prompt is shown for e.g. a restart (stop+start).
        var commands = string.Join("; ", scVerbs.Select(v => $"sc.exe {v} {ServiceName}; Start-Sleep -Seconds 2"));
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -Command \"{commands}\"")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // UAC prompt cancelled or launch failed
        }
    }
}
