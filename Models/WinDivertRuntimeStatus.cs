namespace WpfApp1.Models;

public sealed class WinDivertRuntimeStatus
{
    public bool DllPresent { get; init; }
    public bool DriverFilePresent { get; init; }
    public bool DllLoaded { get; init; }
    public bool IsInitialized { get; init; }
    public bool IsRunning { get; init; }
    public bool HandleOpened { get; init; }
    public bool SocketHandleOpened { get; init; }
    public int MonitoredProcessCount { get; init; }
    public int TrackedFlowCount { get; init; }
    public long LoopIterationCount { get; init; }
    public long PacketReceiveCount { get; init; }
    public long PacketSendCount { get; init; }
    public long SocketEventCount { get; init; }
    public long MatchedSocketEventCount { get; init; }
    public long MatchedPacketCount { get; init; }
    public long MatchedByteCount { get; init; }
    public long UnmatchedPacketCount { get; init; }
    public int LocalProxyPortCount { get; init; }
    public uint LastMatchedProcessId { get; init; }
    public uint LastPacketProcessId { get; init; }
    public uint LastSocketProcessId { get; init; }
    public uint LastSocketEventCode { get; init; }
    public string LastTrackedSocketSummary { get; init; } = string.Empty;
    public string LastUnmatchedPacketSummary { get; init; } = string.Empty;
    public string LastUnmatchedReason { get; init; } = string.Empty;
    public string ActiveFilter { get; init; } = string.Empty;
    public string DllFileName { get; init; } = string.Empty;
    public string DriverFileName { get; init; } = string.Empty;
    public string DllPath { get; init; } = string.Empty;
    public string DriverPath { get; init; } = string.Empty;
    public string SearchRootsDisplay { get; init; } = string.Empty;
    public string LastError { get; init; } = string.Empty;
}
