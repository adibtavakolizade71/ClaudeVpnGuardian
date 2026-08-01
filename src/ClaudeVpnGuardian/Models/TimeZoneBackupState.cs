namespace ClaudeVpnGuardian.Models;

/// <summary>
/// Persisted by <c>TimeZoneGuardService</c> so the original system time zone can be
/// restored even if the service crashes mid-session (the next startup reconciles back
/// to it) or if the Tray runs Emergency Restore / Panic Reset while the service is
/// stopped.
/// </summary>
public sealed class TimeZoneBackupState
{
    public bool Changed { get; set; }

    public string OriginalTimeZoneId { get; set; } = string.Empty;
}
