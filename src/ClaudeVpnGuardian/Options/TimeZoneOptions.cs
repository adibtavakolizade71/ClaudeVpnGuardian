namespace ClaudeVpnGuardian.Options;

public sealed class TimeZoneOptions
{
    public const string SectionName = "TimeZone";

    /// <summary>
    /// When true, the system time zone is forced to <see cref="TimeZoneId"/> for the
    /// whole protected session (from service start until protection is explicitly
    /// disabled / the service stops), then restored to the user's real time zone.
    /// Defaults to off - this is a cosmetic/policy nicety, never part of the kill
    /// switch.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Windows time zone ID (the same value returned by `tzutil /g` /
    /// <see cref="TimeZoneInfo.Local.Id"/>), e.g. "Iran Standard Time" or
    /// "W. Europe Standard Time". When empty, the time zone is derived from the
    /// country the VPN currently exits through instead (best-effort country->zone map).
    /// </summary>
    public string TimeZoneId { get; set; } = string.Empty;

    public string StateFilePath { get; set; } = "%ProgramData%\\ClaudeVpnGuardian\\timezone-backup.json";
}
