namespace ClaudeVpnGuardian.Options;

public sealed class ClaudeOptions
{
    public const string SectionName = "Claude";

    public List<string> ProcessNames { get; set; } = new() { "Claude", "node" };

    public bool AutoRestart { get; set; } = true;

    public int RestartDelaySeconds { get; set; } = 3;
}
