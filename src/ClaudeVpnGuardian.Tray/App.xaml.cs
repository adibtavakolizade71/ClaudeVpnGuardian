using System.Diagnostics;
using System.ServiceProcess;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using ClaudeVpnGuardian.Tray.Models;
using ClaudeVpnGuardian.Tray.Services;
using ClaudeVpnGuardian.Tray.Windows;

namespace ClaudeVpnGuardian.Tray;

/// <summary>
/// Hosts the tray icon for the process lifetime. This class - and the Tray project as
/// a whole - contains NO protection logic: every action either (a) reads status the
/// service already published (status.json, Windows's own service status), (b)
/// launches ClaudeVpnGuardian.exe as a child process with a recovery/diagnostic CLI
/// flag, or (c) performs plain process/service management (restart Claude, restart
/// the service) that makes no security decision of its own.
/// </summary>
public partial class App : System.Windows.Application
{
    private NotifyIcon? _notifyIcon;
    private DispatcherTimer? _statusTimer;
    private TrayState _lastState = TrayState.ServiceUnavailable;
    private ServiceControllerStatus? _lastServiceStatus;
    private bool _operationInProgress;
    private StatusWindow? _statusWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (SafeModeDetector.IsSafeMode())
        {
            System.Windows.MessageBox.Show(
                "Windows has started in Safe Mode. Claude VPN Guardian's protection cannot reliably operate in Safe Mode " +
                "(most network drivers and services are unavailable), so it will not attempt to engage protection here.\n\n" +
                "Use 'Emergency Restore' from the tray icon's menu if you need to undo any previously-applied DNS/firewall/IPv6 changes.",
                "Claude VPN Guardian - Safe Mode Detected",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Icon = TrayIconFactory.CreateStatusIcon(TrayState.ServiceUnavailable),
            Text = TrayIconFactory.Tooltip(TrayState.ServiceUnavailable),
            ContextMenuStrip = BuildContextMenu()
        };
        _notifyIcon.DoubleClick += (_, _) => OpenStatusWindow();
        _notifyIcon.BalloonTipClicked += (_, _) => OpenStatusWindow();

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();

        RefreshStatus();
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();

        menu.Items.Add("Open Status", null, (_, _) => OpenStatusWindow());
        menu.Items.Add("Open Logs", null, (_, _) => OpenLogs());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Restart Claude", null, (_, _) => DoRestartClaude());
        menu.Items.Add("Restart Service", null, async (_, _) => await DoRestartServiceAsync());
        menu.Items.Add("Reapply Protection", null, async (_, _) => await DoReapplyProtectionAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Select VPN Adapter...", null, (_, _) => OpenWindow(() => new AdapterSelectorWindow()));
        menu.Items.Add("Run Diagnostics", null, (_, _) => OpenWindow(() => new DiagnosticsWindow()));
        menu.Items.Add("Open Configuration", null, (_, _) => OpenWindow(() => new ConfigWindow()));
        menu.Items.Add("Backups...", null, (_, _) => OpenWindow(() => new BackupsWindow()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Emergency Restore", null, async (_, _) => await DoEmergencyRestoreAsync());
        menu.Items.Add("Panic Reset", null, async (_, _) => await DoPanicResetAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("About", null, (_, _) => OpenWindow(() => new AboutWindow()));
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());

        return menu;
    }

    private void RefreshStatus()
    {
        var polled = StatusPoller.Poll();

        if (!_operationInProgress &&
            _lastServiceStatus == ServiceControllerStatus.Running &&
            polled.ServiceStatus is not null && polled.ServiceStatus != ServiceControllerStatus.Running)
        {
            NotifyServiceStoppedUnexpectedly();
        }

        _lastServiceStatus = polled.ServiceStatus;

        if (polled.State != _lastState)
        {
            _lastState = polled.State;
        }

        var extra = polled.Snapshot is not null
            ? $"VPN: {(polled.Snapshot.VpnHealthy ? "Healthy" : "Unhealthy")} | Claude: {(polled.Snapshot.ClaudeRunning ? "Running" : "Not running")}"
            : null;

        if (_notifyIcon is not null)
        {
            var oldIcon = _notifyIcon.Icon;
            _notifyIcon.Icon = TrayIconFactory.CreateStatusIcon(polled.State);
            oldIcon?.Dispose();
            _notifyIcon.Text = TrayIconFactory.Tooltip(polled.State, extra);
        }

        _statusWindow?.UpdateFromPoll(polled);
    }

    private void NotifyServiceStoppedUnexpectedly()
    {
        _notifyIcon?.ShowBalloonTip(
            10000,
            "Claude VPN Guardian",
            "The service stopped unexpectedly. Click here, or use the tray menu, to Restart Service or run Emergency Restore.",
            ToolTipIcon.Warning);
    }

    private void OpenStatusWindow()
    {
        if (_statusWindow is null || !_statusWindow.IsLoaded)
        {
            _statusWindow = new StatusWindow();
            _statusWindow.Closed += (_, _) => _statusWindow = null;
            _statusWindow.Show();
        }
        else
        {
            _statusWindow.Activate();
        }
    }

    private static void OpenWindow(Func<Window> factory)
    {
        var window = factory();
        window.Show();
        window.Activate();
    }

    private static void OpenLogs()
    {
        try
        {
            if (File.Exists(GuardianPaths.TodaysLogFile))
            {
                Process.Start(new ProcessStartInfo(GuardianPaths.TodaysLogFile) { UseShellExecute = true });
            }
            else if (Directory.Exists(GuardianPaths.LogsDir))
            {
                Process.Start(new ProcessStartInfo(GuardianPaths.LogsDir) { UseShellExecute = true });
            }
            else
            {
                System.Windows.MessageBox.Show("No log files found yet.", "Claude VPN Guardian", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not open logs: {ex.Message}", "Claude VPN Guardian", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void DoRestartClaude()
    {
        var ok = ClaudeProcessHelper.RestartClaude();
        System.Windows.MessageBox.Show(
            ok ? "Claude has been restarted." : "Could not restart Claude - its executable path is not yet known (it must have run at least once) or it failed to launch.",
            "Restart Claude",
            MessageBoxButton.OK,
            ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private async Task DoRestartServiceAsync()
    {
        var confirm = System.Windows.MessageBox.Show(
            "Restart the ClaudeVpnGuardian service now? Protection remains fail-closed while it restarts.",
            "Restart Service", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _operationInProgress = true;
        try
        {
            var ok = await ServiceControlHelper.RestartAsync();
            System.Windows.MessageBox.Show(
                ok ? "Service restarted." : "Could not restart the service - check that you approved the elevation prompt.",
                "Restart Service", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            _operationInProgress = false;
            RefreshStatus();
        }
    }

    private async Task DoReapplyProtectionAsync()
    {
        // "Reapply Protection" = force the service to re-run its fail-closed startup
        // sequence (crash-safe cleanup, then a fresh lockdown evaluation) - restarting
        // the service is exactly that; there is no separate protection-logic path for
        // the Tray to invoke, by design.
        _operationInProgress = true;
        try
        {
            var ok = await ServiceControlHelper.RestartAsync();
            System.Windows.MessageBox.Show(
                ok ? "Protection has been reapplied (service restarted)." : "Could not reapply protection - check that you approved the elevation prompt.",
                "Reapply Protection", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            _operationInProgress = false;
            RefreshStatus();
        }
    }

    private static async Task DoEmergencyRestoreAsync()
    {
        var confirm = System.Windows.MessageBox.Show(
            "Emergency Restore will restore DNS, IPv6, and firewall settings to normal, remove all ClaudeVpnGuardian rules, and " +
            "flush the DNS cache. This requires an administrator prompt. Continue?",
            "Emergency Restore", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var result = await GuardianCliInvoker.RunElevatedAsync("--panic-reset", TimeSpan.FromSeconds(60));
        System.Windows.MessageBox.Show(
            result.Launched && result.ExitCode == 0
                ? "Emergency Restore completed successfully. No reboot is required."
                : $"Emergency Restore did not complete successfully ({result.StdErr}). See the log file for details.",
            "Emergency Restore",
            MessageBoxButton.OK,
            result.Launched && result.ExitCode == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private static async Task DoPanicResetAsync()
    {
        var confirm = System.Windows.MessageBox.Show(
            "Panic Reset restores EVERY system change ClaudeVpnGuardian could ever have made, even if the service is stopped. " +
            "It is safe to run more than once. This requires an administrator prompt. Continue?",
            "Panic Reset", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var result = await GuardianCliInvoker.RunElevatedAsync("--panic-reset", TimeSpan.FromSeconds(60));
        System.Windows.MessageBox.Show(
            result.Launched && result.ExitCode == 0
                ? "Panic Reset completed successfully. No reboot is required."
                : $"Panic Reset did not complete successfully ({result.StdErr}). See the log file for details.",
            "Panic Reset",
            MessageBoxButton.OK,
            result.Launched && result.ExitCode == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void ExitApplication()
    {
        _statusTimer?.Stop();
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }

        Shutdown();
    }
}
