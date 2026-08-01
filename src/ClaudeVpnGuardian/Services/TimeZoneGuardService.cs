using System.Text.Json;
using ClaudeVpnGuardian.Interop;
using ClaudeVpnGuardian.Models;
using ClaudeVpnGuardian.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClaudeVpnGuardian.Services;

/// <summary>
/// Forces the system time zone to a configured value for the whole protected session
/// and restores the original one when protection is disabled. Uses `tzutil /s` (the
/// standard Windows time zone setter) - the service runs as LocalSystem so it has the
/// required privilege. The original time zone is persisted to a state file so it can
/// be restored crash-safely even if the service dies mid-session.
/// </summary>
public sealed class TimeZoneGuardService : ITimeZoneGuardService, IDisposable
{
    private readonly TimeZoneOptions _options;
    private readonly ILogger<TimeZoneGuardService> _logger;
    private readonly string _stateFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public TimeZoneGuardService(IOptionsMonitor<TimeZoneOptions> options, ILogger<TimeZoneGuardService> logger)
    {
        _options = options.CurrentValue;
        _logger = logger;
        _stateFilePath = Environment.ExpandEnvironmentVariables(options.CurrentValue.StateFilePath);
    }

    public async Task ApplyAsync(string? countryCode, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var state = LoadState();

            var targetId = ResolveTargetTimeZoneId(countryCode);
            if (targetId is null)
            {
                return;
            }

            var currentId = TimeZoneInfo.Local.Id;
            if (string.Equals(currentId, targetId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var result = await SetTimeZoneAsync(targetId, cancellationToken);
            if (result != 0)
            {
                _logger.LogError("Failed to set system time zone to {Target} (tzutil exit code {ExitCode})", targetId, result);
                return;
            }

            if (state.Changed)
            {
                _logger.LogInformation("System time zone updated from {Current} to {Target} (VPN exit country / target changed)", currentId, targetId);
                return;
            }

            state.Changed = true;
            state.OriginalTimeZoneId = currentId;
            SaveState(state);

            _logger.LogWarning("System time zone changed from {Current} to {Target} for the protected session", currentId, targetId);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RestoreAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var state = LoadState();
            if (!state.Changed)
            {
                return;
            }

            var originalId = state.OriginalTimeZoneId;
            state.Changed = false;
            state.OriginalTimeZoneId = string.Empty;
            SaveState(state);

            if (string.IsNullOrWhiteSpace(originalId))
            {
                return;
            }

            var result = await SetTimeZoneAsync(originalId, cancellationToken);
            if (result != 0)
            {
                _logger.LogError("Failed to restore system time zone to {Original} (tzutil exit code {ExitCode})", originalId, result);
                return;
            }

            _logger.LogInformation("System time zone restored to {Original}", originalId);
        }
        finally
        {
            _lock.Release();
        }
    }

    public bool IsApplied()
    {
        try
        {
            return LoadState().Changed;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read time zone backup state from {Path}", _stateFilePath);
            return false;
        }
    }

    public void Dispose() => _lock.Dispose();

    /// <summary>
    /// Resolution order: an explicitly configured, valid time zone always wins;
    /// otherwise the VPN exit country's time zone is used (the country-to-zone map is
    /// best-effort, so an unmapped country simply means no forcing).
    /// </summary>
    public string? ResolveTargetTimeZoneId(string? countryCode)
    {
        if (!_options.Enabled)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(_options.TimeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZoneId).Id;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Timezone '{TimeZoneId}' is not a valid Windows time zone ID - falling back to the VPN exit country", _options.TimeZoneId);
                return null;
            }
        }

        if (CountryTimeZoneMapper.TryGetTimeZoneId(countryCode ?? string.Empty, out var countryZoneId))
        {
            return countryZoneId;
        }

        return null;
    }

    /// <summary>
    /// The Windows time zone ID may contain spaces (e.g. "Iran Standard Time"), so it
    /// must be quoted on the tzutil command line.
    /// </summary>
    private static async Task<int> SetTimeZoneAsync(string timeZoneId, CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunAsync("tzutil.exe", $"/s \"{timeZoneId}\"", cancellationToken);
        return result.ExitCode;
    }

    private TimeZoneBackupState LoadState()
    {
        try
        {
            if (File.Exists(_stateFilePath))
            {
                var json = File.ReadAllText(_stateFilePath);
                return JsonSerializer.Deserialize<TimeZoneBackupState>(json) ?? new TimeZoneBackupState();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load time zone backup state from {Path}", _stateFilePath);
        }

        return new TimeZoneBackupState();
    }

    private void SaveState(TimeZoneBackupState state)
    {
        try
        {
            var directory = Path.GetDirectoryName(_stateFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_stateFilePath, json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save time zone backup state to {Path}", _stateFilePath);
        }
    }
}
