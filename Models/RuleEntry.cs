using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace WpfApp1.Models;

public sealed class RuleEntry : INotifyPropertyChanged
{
    private string _ruleName = string.Empty;
    private string _matchType = "ProcessName";
    private string _matchValue = string.Empty;
    private string _proxyName = string.Empty;
    private string _proxyAddress = string.Empty;
    private bool _enabled = true;
    private DateTimeOffset _createdAt = DateTimeOffset.Now;

    public Guid Id { get; } = Guid.NewGuid();

    public string RuleName
    {
        get => _ruleName;
        set => SetField(ref _ruleName, value);
    }

    public string MatchType
    {
        get => _matchType;
        set => SetField(ref _matchType, value);
    }

    public string MatchValue
    {
        get => _matchValue;
        set => SetField(ref _matchValue, value);
    }

    public string ProxyName
    {
        get => _proxyName;
        set => SetField(ref _proxyName, value);
    }

    public string ProxyAddress
    {
        get => _proxyAddress;
        set => SetField(ref _proxyAddress, value);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetField(ref _enabled, value))
            {
                OnPropertyChanged(nameof(Status));
            }
        }
    }

    public DateTimeOffset CreatedAt
    {
        get => _createdAt;
        set
        {
            if (SetField(ref _createdAt, value))
            {
                OnPropertyChanged(nameof(CreatedAtDisplay));
            }
        }
    }

    public string Status => Enabled ? "启用" : "停用";

    public string CreatedAtDisplay => CreatedAt.ToLocalTime().ToString("MM-dd HH:mm");

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
