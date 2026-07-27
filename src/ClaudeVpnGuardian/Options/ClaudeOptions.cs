namespace ClaudeVpnGuardian.Options;

public sealed class ClaudeOptions
{
    public const string SectionName = "Claude";

    /// <summary>
    /// ProcessNames[0] is the tracked "root" process (Claude itself); every other
    /// entry is a "child" name only killed/blocked when it's a verified descendant of
    /// a tracked root process (see ClaudeProcessGuardService) - so an unrelated
    /// process that happens to share one of these names (e.g. someone's own "node.exe"
    /// dev server) is never touched. "cowork-svc" is Claude Code's coworking/session
    /// helper process, which needs the same protection as any other Claude-spawned
    /// child process.
    /// </summary>
    public List<string> ProcessNames { get; set; } = new() { "Claude", "node", "cowork-svc" };

    public bool AutoRestart { get; set; } = true;

    public int RestartDelaySeconds { get; set; } = 3;
}
