namespace ClaudeVpnGuardian.Services;

public sealed record PublicIpCheckResult(bool Ok, string? PublicIp, string? CountryCode, string? Reason);

public interface IPublicIpValidator
{
    /// <summary>
    /// Determines the current public egress IP and its country, trying multiple
    /// providers (falling through on failure/timeout) and caching the result for a
    /// short, configurable window so the 10s watchdog doesn't hammer external services.
    /// Failing every provider is treated as a failed (fail-closed) check.
    /// </summary>
    Task<PublicIpCheckResult> CheckAsync(CancellationToken cancellationToken);
}
