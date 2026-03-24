using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace WpfApp1.Models;

public sealed class RuntimeRouteStat : INotifyPropertyChanged
{
    private string _ruleName = string.Empty;
    private string _proxyName = string.Empty;
    private string _proxyAddress = string.Empty;
    private uint _processId;
    private string _processName = string.Empty;
    private long _packetCount;
    private long _byteCount;
    private DateTimeOffset _lastHitAt = DateTimeOffset.Now;

    public string RuleName
    {
        get => _ruleName;
        set => SetField(ref _ruleName, value);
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

    public uint ProcessId
    {
        get => _processId;
        set
        {
            if (SetField(ref _processId, value))
            {
                OnPropertyChanged(nameof(ProcessDisplay));
            }
        }
    }

    public string ProcessName
    {
        get => _processName;
        set
        {
            if (SetField(ref _processName, value))
            {
                OnPropertyChanged(nameof(ProcessDisplay));
            }
        }
    }

    public long PacketCount
    {
        get => _packetCount;
        set => SetField(ref _packetCount, value);
    }

    public long ByteCount
    {
        get => _byteCount;
        set => SetField(ref _byteCount, value);
    }

    public DateTimeOffset LastHitAt
    {
        get => _lastHitAt;
        set
        {
            if (SetField(ref _lastHitAt, value))
            {
                OnPropertyChanged(nameof(LastHitDisplay));
            }
        }
    }

    public string ProcessDisplay => $"{ProcessName} ({ProcessId})";

    public string LastHitDisplay => LastHitAt.ToLocalTime().ToString("HH:mm:ss");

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
