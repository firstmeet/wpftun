namespace WpfApp1.Models;

public sealed class WinDivertRuntimeSnapshot
{
    public string BaseDirectory { get; set; } = AppContext.BaseDirectory;

    public List<string> SearchRoots { get; set; } = [];

    public List<string> DetectedFiles { get; set; } = [];

    public string? DllPath { get; set; }

    public string? DriverPath { get; set; }

    public bool HasDll => !string.IsNullOrWhiteSpace(DllPath);

    public bool HasDriver => !string.IsNullOrWhiteSpace(DriverPath);

    public bool IsReady => HasDll && HasDriver;

    public bool IsInitialized { get; set; }

    public WinDivertRuntimeState State { get; set; } = WinDivertRuntimeState.Unknown;

    public string LastError { get; set; } = string.Empty;

    public DateTimeOffset LastCheckedAt { get; set; } = DateTimeOffset.MinValue;

    public string StateDisplay => State switch
    {
        WinDivertRuntimeState.Running => "运行中",
        WinDivertRuntimeState.Ready => "已就绪",
        WinDivertRuntimeState.Stopped => "已停止",
        WinDivertRuntimeState.MissingFiles => "缺少文件",
        WinDivertRuntimeState.NotReady => "未就绪",
        WinDivertRuntimeState.Error => "异常",
        _ => "未知"
    };

    public string FilesDisplay => DetectedFiles.Count == 0 ? "未发现 WinDivert 文件" : string.Join("; ", DetectedFiles);

    public string SummaryDisplay
        => $"DLL: {(HasDll ? "已找到" : "未找到")}, 驱动: {(HasDriver ? "已找到" : "未找到")}, 状态: {StateDisplay}";
}
