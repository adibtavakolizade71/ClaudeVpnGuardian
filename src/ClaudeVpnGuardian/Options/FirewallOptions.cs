namespace ClaudeVpnGuardian.Options;

public sealed class FirewallOptions
{
    public const string SectionName = "Firewall";

    public string RuleNamePrefix { get; set; } = "ClaudeVpnGuardian_Block_All_NonVPN";
}
