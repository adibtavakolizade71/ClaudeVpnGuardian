using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeVpnGuardian.Tray.Services;

/// <summary>
/// "Restart Claude" is a plain user-requested process-management convenience action -
/// it makes no security decision (it does not decide whether Claude is *allowed* to
/// run, that is entirely the service's job) - so it is implemented here directly
/// rather than by shelling out to the guardian executable.
/// </summary>
public static class ClaudeProcessHelper
{
    public static bool RestartClaude()
    {
        var rootName = ReadConfiguredRootProcessName();
        var exePath = FindKnownClaudePath();

        try
        {
            foreach (var process in Process.GetProcessesByName(rootName))
            {
                using (process)
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch
                    {
                        // already exiting
                    }
                }
            }
        }
        catch
        {
            // no matching processes, or access denied to some of them - proceed to relaunch anyway
        }

        if (exePath is null || !File.Exists(exePath))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadConfiguredRootProcessName()
    {
        try
        {
            var appSettingsPath = GuardianPaths.AppSettingsFile();
            if (appSettingsPath is not null)
            {
                var json = JsonNode.Parse(File.ReadAllText(appSettingsPath));
                var names = json?["Claude"]?["ProcessNames"]?.AsArray();
                var first = names?.FirstOrDefault()?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(first))
                {
                    return first.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? first[..^4] : first;
                }
            }
        }
        catch
        {
            // fall through to default
        }

        return "Claude";
    }

    private static string? FindKnownClaudePath()
    {
        try
        {
            if (!File.Exists(GuardianPaths.KnownClaudePathsFile))
            {
                return null;
            }

            var paths = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(GuardianPaths.KnownClaudePathsFile)) ?? new();
            return paths.FirstOrDefault(File.Exists);
        }
        catch
        {
            return null;
        }
    }
}
