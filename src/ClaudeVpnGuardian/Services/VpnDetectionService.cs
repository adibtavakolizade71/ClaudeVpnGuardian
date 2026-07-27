using System.Net.NetworkInformation;
using System.Net.Sockets;
using ClaudeVpnGuardian.Interop;
using ClaudeVpnGuardian.Models;
using ClaudeVpnGuardian.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClaudeVpnGuardian.Services;

public sealed class VpnDetectionService : IVpnDetectionService
{
    private readonly VpnOptions _options;
    private readonly ILogger<VpnDetectionService> _logger;
    private readonly IPublicIpValidator _publicIpValidator;

    public VpnDetectionService(IOptionsMonitor<VpnOptions> options, ILogger<VpnDetectionService> logger, IPublicIpValidator publicIpValidator)
    {
        _options = options.CurrentValue;
        _logger = logger;
        _publicIpValidator = publicIpValidator;
    }

    public NetworkInterface? FindVpnAdapter()
    {
        var allAdapters = NetworkInterface.GetAllNetworkInterfaces();

        // Prefer the structured, multi-identifier selection made via the Tray app's
        // adapter selector UI (GUID -> MAC -> description -> index -> last-known
        // alias fallback chain - see VpnAdapterResolver) over the legacy regex/plain
        // AdapterPatterns matching. This survives Windows renaming the adapter far
        // more reliably than name matching alone, and never depends on FriendlyName
        // by itself.
        var selection = VpnAdapterSelectionStore.Load();
        if (!selection.IsEmpty)
        {
            var resolved = VpnAdapterResolver.Resolve(selection, allAdapters);
            if (resolved is not null)
            {
                if (!string.Equals(selection.LastKnownAlias, resolved.Name, StringComparison.Ordinal))
                {
                    selection.LastKnownAlias = resolved.Name;
                    try
                    {
                        VpnAdapterSelectionStore.Save(selection);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to persist updated LastKnownAlias for the selected VPN adapter");
                    }
                }

                return resolved;
            }

            _logger.LogWarning(
                "The VPN adapter selected via the Tray app's adapter selector (GUID {Guid}, last known alias '{Alias}') " +
                "could not be found by any identifier - it may have been removed. Falling back to Vpn:AdapterPatterns, if configured.",
                selection.Guid, selection.LastKnownAlias);
        }

        var patterns = _options.AdapterPatterns;
        if (patterns.Count == 0)
        {
            return null;
        }

        return allAdapters.FirstOrDefault(nic =>
            AdapterPatternMatcher.IsMatch(nic.Description, patterns) ||
            AdapterPatternMatcher.IsMatch(nic.Name, patterns));
    }

    public IReadOnlyList<NetworkInterface> GetNonVpnAdapters(NetworkInterface? vpnAdapter)
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic => nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Where(nic => vpnAdapter is null || nic.Id != vpnAdapter.Id)
            .ToList();
    }

    public async Task<VpnHealthResult> CheckHealthAsync(CancellationToken cancellationToken)
    {
        // 1. Adapter exists (matched via regex-or-literal, case-insensitive, against both
        //    InterfaceDescription and InterfaceAlias - survives Windows renaming the adapter).
        var adapter = FindVpnAdapter();
        if (adapter is null)
        {
            return VpnHealthResult.Unhealthy("VPN adapter not found (no adapter matched configured patterns)");
        }

        // 2. Adapter status is Up
        if (adapter.OperationalStatus != OperationalStatus.Up)
        {
            return VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' is not Up (status: {adapter.OperationalStatus})", adapter);
        }

        var ipProps = adapter.GetIPProperties();

        // 3. Adapter has an IPv4 address
        var ipv4Address = ipProps.UnicastAddresses
            .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
        if (ipv4Address is null)
        {
            return VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' has no IPv4 address", adapter);
        }

        // 4. Adapter has a default gateway
        var gateway = ipProps.GatewayAddresses
            .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
        if (gateway is null)
        {
            return VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' has no default gateway", adapter);
        }

        // 5. Default route goes through the VPN adapter
        IPv4InterfaceProperties? ipv4Props;
        try
        {
            ipv4Props = ipProps.GetIPv4Properties();
        }
        catch (NetworkInformationException)
        {
            ipv4Props = null;
        }

        var bestIfIndex = IpHelper.GetDefaultRouteInterfaceIndex();
        if (bestIfIndex is null || ipv4Props is null || bestIfIndex.Value != ipv4Props.Index)
        {
            return VpnHealthResult.Unhealthy(
                $"Default route does not go through VPN adapter '{adapter.Name}' (default-route ifIndex={bestIfIndex}, vpn ifIndex={ipv4Props?.Index})",
                adapter);
        }

        // 6. Internet connectivity works
        if (!await HasInternetConnectivityAsync(cancellationToken))
        {
            return VpnHealthResult.Unhealthy("No internet connectivity through VPN adapter", adapter);
        }

        // 7. Public IP is not from a blocked country (e.g. Iran) - multi-provider, cached, fail-closed.
        var ipCheck = await _publicIpValidator.CheckAsync(cancellationToken);
        if (!ipCheck.Ok)
        {
            return VpnHealthResult.Unhealthy(ipCheck.Reason ?? "Public IP validation failed", adapter);
        }

        // 8. DNS resolution works through the VPN's own DNS server(s)
        var vpnDnsServers = ipProps.DnsAddresses
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .ToList();

        if (vpnDnsServers.Count == 0)
        {
            return VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' has no DNS servers configured", adapter);
        }

        bool dnsOk = false;
        foreach (var dns in vpnDnsServers)
        {
            if (await DnsProbe.CanResolveAsync(dns, _options.DnsTestQueryName, _options.DnsTestTimeoutMs, cancellationToken))
            {
                dnsOk = true;
                break;
            }
        }

        if (!dnsOk)
        {
            return VpnHealthResult.Unhealthy($"DNS resolution failed through VPN DNS server(s): {string.Join(", ", vpnDnsServers)}", adapter);
        }

        return VpnHealthResult.Success(adapter, vpnDnsServers.Select(a => a.ToString()).ToList());
    }

    private async Task<bool> HasInternetConnectivityAsync(CancellationToken cancellationToken)
    {
        foreach (var host in _options.ConnectivityTestHosts)
        {
            try
            {
                using var client = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(_options.ConnectivityTestTimeoutMs);

                await client.ConnectAsync(host, _options.ConnectivityTestPort, cts.Token);
                if (client.Connected)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Connectivity probe to {Host}:{Port} failed", host, _options.ConnectivityTestPort);
            }
        }

        return false;
    }
}
