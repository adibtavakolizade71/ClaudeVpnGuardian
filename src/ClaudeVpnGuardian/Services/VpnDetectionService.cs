using System.Net;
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
        var steps = new List<HealthCheckStep>();

        // 1. Adapter exists (matched via regex-or-literal, case-insensitive, against both
        //    InterfaceDescription and InterfaceAlias - survives Windows renaming the adapter).
        var adapter = FindVpnAdapter();
        if (adapter is null)
        {
            steps.Add(new HealthCheckStep("Adapter Found", false, "No adapter matched the configured selection/patterns"));
            return LogAndReturn(VpnHealthResult.Unhealthy("VPN adapter not found (no adapter matched configured patterns)", null, steps));
        }

        steps.Add(new HealthCheckStep("Adapter Found", true, $"'{adapter.Name}' ({adapter.Description})"));

        // 2. Adapter status is Up
        if (adapter.OperationalStatus != OperationalStatus.Up)
        {
            steps.Add(new HealthCheckStep("Adapter Up", false, $"Status: {adapter.OperationalStatus}"));
            return LogAndReturn(VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' is not Up (status: {adapter.OperationalStatus})", adapter, steps));
        }

        steps.Add(new HealthCheckStep("Adapter Up", true, "Status: Up"));

        var ipProps = adapter.GetIPProperties();

        // 3. Adapter has an IPv4 address
        var ipv4Address = ipProps.UnicastAddresses
            .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
        if (ipv4Address is null)
        {
            steps.Add(new HealthCheckStep("IPv4 Address", false, "No IPv4 unicast address on adapter"));
            return LogAndReturn(VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' has no IPv4 address", adapter, steps));
        }

        steps.Add(new HealthCheckStep("IPv4 Address", true, ipv4Address.Address.ToString()));

        // 4. Adapter has a default gateway
        var gateway = ipProps.GatewayAddresses
            .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
        if (gateway is null)
        {
            steps.Add(new HealthCheckStep("Gateway", false, "No default gateway configured on adapter"));
            return LogAndReturn(VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' has no default gateway", adapter, steps));
        }

        steps.Add(new HealthCheckStep("Gateway", true, gateway.Address.ToString()));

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
            steps.Add(new HealthCheckStep(
                "Default Route", false,
                $"Expected interface index {ipv4Props?.Index.ToString() ?? "unknown"} ('{adapter.Name}'), actual default-route interface index {bestIfIndex?.ToString() ?? "unknown"}"));
            return LogAndReturn(VpnHealthResult.Unhealthy(
                $"Default route does not go through VPN adapter '{adapter.Name}' (default-route ifIndex={bestIfIndex}, vpn ifIndex={ipv4Props?.Index})",
                adapter, steps));
        }

        steps.Add(new HealthCheckStep("Default Route", true, $"ifIndex {bestIfIndex} ('{adapter.Name}')"));

        // 6. Internet connectivity works - bound to the VPN adapter's own local IP (see
        //    HasInternetConnectivityAsync) so this measures the VPN's actual egress path,
        //    not whatever interface the OS's per-destination routing happens to pick.
        if (!await HasInternetConnectivityAsync(ipv4Address.Address, cancellationToken))
        {
            steps.Add(new HealthCheckStep("Internet", false, $"No connection via {ipv4Address.Address} to any of: {string.Join(", ", _options.ConnectivityTestHosts)}"));
            return LogAndReturn(VpnHealthResult.Unhealthy("No internet connectivity through VPN adapter", adapter, steps));
        }

        steps.Add(new HealthCheckStep("Internet", true, $"Connected via {ipv4Address.Address}"));

        // 7. Public IP is not from a blocked country (e.g. Iran) - multi-provider, cached,
        //    fail-closed, and bound to the VPN adapter's own address for the same reason
        //    as the connectivity check above.
        var ipCheck = await _publicIpValidator.CheckAsync(ipv4Address.Address, cancellationToken);
        steps.Add(new HealthCheckStep("Public IP", ipCheck.PublicIp is not null, ipCheck.PublicIp ?? "unknown"));
        steps.Add(new HealthCheckStep("Country", ipCheck.Ok, ipCheck.CountryCode ?? "unknown"));
        if (!ipCheck.Ok)
        {
            return LogAndReturn(VpnHealthResult.Unhealthy(ipCheck.Reason ?? "Public IP validation failed", adapter, steps));
        }

        // 8. DNS resolution works through the VPN's own DNS server(s)
        var vpnDnsServers = ipProps.DnsAddresses
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .ToList();

        if (vpnDnsServers.Count == 0)
        {
            steps.Add(new HealthCheckStep("DNS", false, "No DNS servers configured on adapter"));
            return LogAndReturn(VpnHealthResult.Unhealthy($"VPN adapter '{adapter.Name}' has no DNS servers configured", adapter, steps));
        }

        bool dnsOk = false;
        IPAddress? workingDns = null;
        foreach (var dns in vpnDnsServers)
        {
            if (await DnsProbe.CanResolveAsync(dns, _options.DnsTestQueryName, _options.DnsTestTimeoutMs, cancellationToken))
            {
                dnsOk = true;
                workingDns = dns;
                break;
            }
        }

        if (!dnsOk)
        {
            steps.Add(new HealthCheckStep("DNS", false, $"Could not resolve '{_options.DnsTestQueryName}' via any of: {string.Join(", ", vpnDnsServers)}"));
            return LogAndReturn(VpnHealthResult.Unhealthy($"DNS resolution failed through VPN DNS server(s): {string.Join(", ", vpnDnsServers)}", adapter, steps));
        }

        steps.Add(new HealthCheckStep("DNS", true, $"Resolved '{_options.DnsTestQueryName}' via {workingDns}"));

        return LogAndReturn(VpnHealthResult.Success(adapter, vpnDnsServers.Select(a => a.ToString()).ToList(), steps));
    }

    /// <summary>
    /// Logs every step's PASS/FAIL outcome and the concrete values checked, plus the
    /// final decision, at Information level on EVERY evaluation - not just on
    /// healthy/unhealthy transition edges. Before this, only the transition-edge
    /// "VPN lost / unhealthy: {reason}" WARN line was visible at the file log's
    /// Information minimum level; every other evaluation logged its detail at Debug,
    /// which is not written to guardian-*.log by default. That made it impossible to
    /// see WHY a given watchdog tick considered the VPN unhealthy (or "still healthy")
    /// without changing the log level, which is exactly the visibility gap that made
    /// this bug hard to diagnose from the log file alone.
    /// </summary>
    private VpnHealthResult LogAndReturn(VpnHealthResult result)
    {
        var lines = result.Steps.Select(s => $"{s.Name} = {(s.Passed ? "PASS" : "FAIL")} ({s.Detail})");
        _logger.LogInformation(
            "Health check: {Steps} | Overall Health = {Overall}",
            string.Join(" | ", lines),
            result.Healthy ? "HEALTHY" : "UNHEALTHY");
        return result;
    }

    private async Task<bool> HasInternetConnectivityAsync(IPAddress sourceAddress, CancellationToken cancellationToken)
    {
        foreach (var host in _options.ConnectivityTestHosts)
        {
            try
            {
                // Bind the probe socket to the VPN adapter's own address so this check
                // measures connectivity THROUGH the VPN specifically - an unbound
                // TcpClient lets the OS pick whichever interface it considers best for
                // this particular destination, which is not necessarily the same
                // interface the "default route" check above confirmed (a machine with
                // several virtual adapters can have a more specific route to one of
                // these test hosts via a different, non-VPN adapter).
                using var client = new TcpClient(new IPEndPoint(sourceAddress, 0));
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
                _logger.LogDebug(ex, "Connectivity probe to {Host}:{Port} via {SourceAddress} failed", host, _options.ConnectivityTestPort, sourceAddress);
            }
        }

        return false;
    }
}
