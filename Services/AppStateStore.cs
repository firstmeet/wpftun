using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfApp1.Models;

namespace WpfApp1.Services;

public sealed class AppStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _stateFilePath;

    public AppStateStore(string? stateFilePath = null)
    {
        _stateFilePath = stateFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WpfApp1",
            "app-state.json");
    }

    public AppStateSnapshot? Load()
    {
        return LoadFromFile(_stateFilePath);
    }

    public AppStateSnapshot? LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<AppStateSnapshot>(json, SerializerOptions);
    }

    public void Save(bool isRuntimeEnabled, IEnumerable<ProxyEndpoint> proxies, IEnumerable<RuleEntry> rules)
    {
        SaveToFile(_stateFilePath, isRuntimeEnabled, proxies, rules);
    }

    public void SaveToFile(string filePath, bool isRuntimeEnabled, IEnumerable<ProxyEndpoint> proxies, IEnumerable<RuleEntry> rules)
    {
        var snapshot = CreateSnapshot(isRuntimeEnabled, proxies, rules);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
        File.WriteAllText(filePath, json);
    }

    private static AppStateSnapshot CreateSnapshot(bool isRuntimeEnabled, IEnumerable<ProxyEndpoint> proxies, IEnumerable<RuleEntry> rules)
    {
        return new AppStateSnapshot
        {
            IsRuntimeEnabled = isRuntimeEnabled,
            Proxies = proxies.Select(proxy => new ProxyEndpointSnapshot
            {
                Name = proxy.Name,
                Type = proxy.Type,
                Host = proxy.Host,
                Port = proxy.Port,
                Username = proxy.Username,
                Password = proxy.Password,
                Enabled = proxy.Enabled
            }).ToList(),
            Rules = rules.Select(rule => new RuleEntrySnapshot
            {
                RuleName = rule.RuleName,
                MatchType = rule.MatchType,
                MatchValue = rule.MatchValue,
                ProxyName = rule.ProxyName,
                ProxyAddress = rule.ProxyAddress,
                Enabled = rule.Enabled,
                CreatedAt = rule.CreatedAt
            }).ToList()
        };
    }
}
