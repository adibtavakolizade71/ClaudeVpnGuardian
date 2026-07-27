using System.Net.NetworkInformation;

namespace ClaudeVpnGuardian.Models;

public sealed class VpnHealthResult
{
    public bool Healthy { get; init; }

    public NetworkInterface? Adapter { get; init; }

    public List<string> FailureReasons { get; init; } = new();

    public List<string> VpnDnsServers { get; init; } = new();

    public static VpnHealthResult Unhealthy(string reason, NetworkInterface? adapter = null) => new()
    {
        Healthy = false,
        Adapter = adapter,
        FailureReasons = new List<string> { reason }
    };

    public static VpnHealthResult Success(NetworkInterface adapter, List<string> vpnDnsServers) => new()
    {
        Healthy = true,
        Adapter = adapter,
        VpnDnsServers = vpnDnsServers
    };
}
