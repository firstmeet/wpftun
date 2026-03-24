namespace WpfApp1.Models;

public sealed class MonitoredProcessBinding
{
    public uint ProcessId { get; init; }

    public string ProcessName { get; init; } = string.Empty;

    public string RuleName { get; init; } = string.Empty;

    public string MatchType { get; init; } = string.Empty;

    public string MatchValue { get; init; } = string.Empty;

    public string ProxyName { get; init; } = string.Empty;

    public string ProxyAddress { get; init; } = string.Empty;
}
