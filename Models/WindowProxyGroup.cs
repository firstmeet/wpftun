using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace WpfApp1.Models;

public sealed class WindowProxyGroup : INotifyPropertyChanged
{
    private bool _highlightEnabled;
    private int _monitoredPidCount;
    private string _windowTitle = string.Empty;
    private string _processName = string.Empty;
    private string _proxyAddress = "socks5://未配置";
    private DateTimeOffset _lastRefreshTime = DateTimeOffset.Now;

    public Guid Id { get; } = Guid.NewGuid();

    public IntPtr Hwnd { get; init; }

    public uint SeedPid { get; init; }

    public string HwndHex => $"0x{Hwnd.ToInt64():X}";

    public string WindowTitle
    {
        get => _windowTitle;
        set => SetField(ref _windowTitle, value);
    }

    public string ProcessName
    {
        get => _processName;
        set => SetField(ref _processName, value);
    }

    public string ProxyAddress
    {
        get => _proxyAddress;
        set => SetField(ref _proxyAddress, value);
    }

    public bool HighlightEnabled
    {
        get => _highlightEnabled;
        set
        {
            if (SetField(ref _highlightEnabled, value))
            {
                OnPropertyChanged(nameof(HighlightState));
            }
        }
    }

    public string HighlightState => HighlightEnabled ? "开启" : "关闭";

    public int MonitoredPidCount
    {
        get => _monitoredPidCount;
        private set => SetField(ref _monitoredPidCount, value);
    }

    public DateTimeOffset LastRefreshTime
    {
        get => _lastRefreshTime;
        private set
        {
            if (SetField(ref _lastRefreshTime, value))
            {
                OnPropertyChanged(nameof(LastRefreshDisplay));
            }
        }
    }

    public string LastRefreshDisplay => LastRefreshTime.ToLocalTime().ToString("HH:mm:ss");

    public ObservableCollection<uint> MonitoredPids { get; } = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateTrackedPids(IEnumerable<uint> pids)
    {
        var ordered = pids.Distinct().Order().ToArray();

        MonitoredPids.Clear();
        foreach (var pid in ordered)
        {
            MonitoredPids.Add(pid);
        }

        MonitoredPidCount = ordered.Length;
        LastRefreshTime = DateTimeOffset.Now;
    }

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
