using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace WpfApp1.Models;

public sealed class ProxyEndpoint : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _type = "SOCKS5";
    private string _host = "127.0.0.1";
    private int _port = 1080;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private bool _enabled = true;

    public Guid Id { get; } = Guid.NewGuid();

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string Type
    {
        get => _type;
        set
        {
            if (SetField(ref _type, value))
            {
                OnPropertyChanged(nameof(DisplayAddress));
            }
        }
    }

    public string Host
    {
        get => _host;
        set
        {
            if (SetField(ref _host, value))
            {
                OnPropertyChanged(nameof(DisplayAddress));
            }
        }
    }

    public int Port
    {
        get => _port;
        set
        {
            if (SetField(ref _port, value))
            {
                OnPropertyChanged(nameof(DisplayAddress));
            }
        }
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetField(ref _username, value))
            {
                OnPropertyChanged(nameof(AuthDisplay));
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetField(ref _password, value))
            {
                OnPropertyChanged(nameof(AuthDisplay));
            }
        }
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

    public string DisplayAddress => $"{Type.ToLowerInvariant()}://{Host}:{Port}";

    public string AuthDisplay => string.IsNullOrWhiteSpace(Username) ? "无" : Username;

    public string Status => Enabled ? "启用" : "禁用";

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
