using WpfApp1.Models;

namespace WpfApp1.Services;

public sealed class RuleProxyCoordinator
{
    public void SyncRulesAfterProxyEdit(IEnumerable<RuleEntry> rules, ProxyEndpoint proxy, string oldName, string oldAddress)
    {
        foreach (var rule in rules.Where(rule => rule.ProxyName == oldName || rule.ProxyAddress == oldAddress))
        {
            rule.ProxyName = proxy.Name;
            rule.ProxyAddress = proxy.DisplayAddress;
        }
    }

    public void SyncRulesAfterProxyToggle(IEnumerable<RuleEntry> rules, ProxyEndpoint proxy)
    {
        foreach (var rule in rules.Where(rule => rule.ProxyName == proxy.Name))
        {
            rule.Enabled = proxy.Enabled;
            rule.ProxyAddress = proxy.DisplayAddress;
        }
    }

    public void DisableRulesForDeletedProxy(IEnumerable<RuleEntry> rules, ProxyEndpoint proxy)
    {
        foreach (var rule in rules.Where(rule => rule.ProxyName == proxy.Name || rule.ProxyAddress == proxy.DisplayAddress))
        {
            rule.Enabled = false;
        }
    }

    public WindowProxyGroup? RemoveWindowGroupForRule(IList<WindowProxyGroup> proxyGroups, RuleEntry rule)
    {
        if (!string.Equals(rule.MatchType, "WindowSeedPid", StringComparison.Ordinal) ||
            !uint.TryParse(rule.MatchValue, out var seedPid))
        {
            return null;
        }

        var group = proxyGroups.FirstOrDefault(item => item.SeedPid == seedPid);
        if (group is null)
        {
            return null;
        }

        proxyGroups.Remove(group);
        return group;
    }
}
