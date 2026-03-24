namespace WpfApp1.Models;

public sealed class AppStateSnapshot
{
    public bool IsRuntimeEnabled { get; set; }

    public List<ProxyEndpointSnapshot> Proxies { get; set; } = [];

    public List<RuleEntrySnapshot> Rules { get; set; } = [];
}

public sealed class ProxyEndpointSnapshot
{
    public string Name { get; set; } = string.Empty;

    public string Type { get; set; } = "SOCKS5";

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 1080;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;
}

public sealed class RuleEntrySnapshot
{
    public string RuleName { get; set; } = string.Empty;

    public string MatchType { get; set; } = "ProcessName";

    public string MatchValue { get; set; } = string.Empty;

    public string ProxyName { get; set; } = string.Empty;

    public string ProxyAddress { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}
