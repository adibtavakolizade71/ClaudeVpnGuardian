namespace ClaudeVpnGuardian.Services;

public interface ITimeZoneGuardService
{
    /// <summary>
    /// For the current protected session, captures the real system time zone and sets
    /// it to the effective target: the explicitly-configured time zone if one is set,
    /// otherwise the time zone of the country the VPN currently exits through
    /// (<paramref name="countryCode"/>, from the GeoIP health check). Idempotent - a
    /// no-op once already applied, and re-applies only when the target changes (e.g.
    /// the VPN fails over to another country). Does nothing when the feature is
    /// disabled or no target can be resolved.
    /// </summary>
    Task ApplyAsync(string? countryCode, CancellationToken cancellationToken);

    /// <summary>
    /// Restores the real system time zone captured by <see cref="ApplyAsync"/>. Safe
    /// to call repeatedly - a no-op when nothing was ever forced.
    /// </summary>
    Task RestoreAsync(CancellationToken cancellationToken);

    /// <summary>True when the time zone was forced this session and not yet restored.</summary>
    bool IsApplied();

    /// <summary>
    /// The effective target time zone ID for the current session (for status display):
    /// the explicitly-configured time zone when one is set, otherwise the VPN exit
    /// country's time zone, otherwise null (feature disabled / nothing to force).
    /// </summary>
    string? ResolveTargetTimeZoneId(string? countryCode);
}
