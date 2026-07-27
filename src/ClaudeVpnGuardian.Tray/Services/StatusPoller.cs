using System.ServiceProcess;
using ClaudeVpnGuardian.Interop;
using ClaudeVpnGuardian.Models;
using ClaudeVpnGuardian.Tray.Models;

namespace ClaudeVpnGuardian.Tray.Services;

public sealed record PolledStatus(TrayState State, StatusSnapshot? Snapshot, ServiceControllerStatus? ServiceStatus);

/// <summary>
/// Computes the Tray's displayed state purely from what the service already reports
/// (status.json) plus Windows's own service status - the Tray never evaluates VPN
/// health itself.
/// </summary>
public static class StatusPoller
{
    private static readonly TimeSpan StaleThreshold = TimeSpan.FromMinutes(2);

    public static PolledStatus Poll()
    {
        var serviceStatus = ServiceControlHelper.GetStatus();

        if (serviceStatus is null || serviceStatus != ServiceControllerStatus.Running)
        {
            return new PolledStatus(TrayState.ServiceUnavailable, null, serviceStatus);
        }

        var snapshot = StatusSnapshotStore.Load();
        if (snapshot is null)
        {
            // Service is running but has not completed its first evaluation yet
            // (e.g. just started) - transient, not a failure.
            return new PolledStatus(TrayState.Connecting, null, serviceStatus);
        }

        if (DateTime.UtcNow - snapshot.LastCheckUtc > StaleThreshold)
        {
            // Service process is running per Windows, but has stopped reporting -
            // treat as unavailable/unknown rather than assuming either healthy or locked down.
            return new PolledStatus(TrayState.ServiceUnavailable, snapshot, serviceStatus);
        }

        var state = snapshot.VpnHealthy ? TrayState.Protected : TrayState.LockdownActive;
        return new PolledStatus(state, snapshot, serviceStatus);
    }
}
