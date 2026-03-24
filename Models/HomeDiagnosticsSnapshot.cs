namespace WpfApp1.Models;

public sealed class HomeDiagnosticsSnapshot
{
    public string DriverStatus { get; init; } = string.Empty;

    public string DriverHint { get; init; } = string.Empty;

    public string RuntimeStatus { get; init; } = string.Empty;

    public string RuntimeHint { get; init; } = string.Empty;

    public string RuleEngineStatus { get; init; } = string.Empty;

    public string RuleEngineHint { get; init; } = string.Empty;

    public string ProxyServiceStatus { get; init; } = string.Empty;

    public string ProxyServiceHint { get; init; } = string.Empty;

    public string FakeIpStatus { get; init; } = string.Empty;

    public int TotalRules { get; init; }

    public int EnabledRules { get; init; }

    public int TotalProxies { get; init; }

    public int EnabledProxies { get; init; }

    public int WindowRuleGroups { get; init; }

    public string WinDivertState { get; init; } = string.Empty;

    public string WinDivertDetails { get; init; } = string.Empty;

    public string WinDivertFiles { get; init; } = string.Empty;

    public DateTimeOffset WinDivertLastChecked { get; init; } = DateTimeOffset.MinValue;

    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.Now;

    public string CheckedAtDisplay => CheckedAt.ToLocalTime().ToString("HH:mm:ss");
}
