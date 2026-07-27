using Serilog;

namespace ClaudeVpnGuardian.Tray.Services;

/// <summary>
/// Finds ClaudeVpnGuardian.exe - install.ps1 publishes the Tray app to the same
/// directory as the service, so the common case is "next to me", with the standard
/// install path as a fallback.
/// </summary>
public static class GuardianLocator
{
    public static string? FindExecutablePath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "ClaudeVpnGuardian.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeVpnGuardian", "ClaudeVpnGuardian.exe")
        };

        var found = candidates.FirstOrDefault(File.Exists);
        if (found is null)
        {
            Log.Error("FindExecutablePath: ClaudeVpnGuardian.exe not found in any candidate location: {Candidates}", string.Join(", ", candidates));
        }
        else
        {
            Log.Debug("FindExecutablePath: resolved to {Path}", found);
        }

        return found;
    }
}
