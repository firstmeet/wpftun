using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using WpfApp1.Models;

namespace WpfApp1.Services;

public sealed class WinDivertRuntimeService
{
    private const int DefaultPacketBufferSize = 0xFFFF;
    private const string DefaultFilter = "true";
    private const ulong WindivertFlagSniff = 1;
    private const ulong WindivertFlagRecvOnly = 4;
    private static readonly string[] DllCandidates = ["WinDivert.dll", "WinDivert64.dll", "WinDivert32.dll"];
    private static readonly string[] DriverCandidates = ["WinDivert.sys", "WinDivert64.sys", "WinDivert32.sys"];

    private delegate nint WinDivertOpenDelegate([MarshalAs(UnmanagedType.LPStr)] string filter, int layer, short priority, ulong flags);
    private delegate bool WinDivertRecvDelegate(nint handle, nint packet, uint packetLen, out uint recvLen, nint addr);
    private delegate bool WinDivertSendDelegate(nint handle, nint packet, uint packetLen, out uint sendLen, nint addr);
    private delegate bool WinDivertCloseDelegate(nint handle);
    private delegate void WinDivertHelperNtohIPv6AddressDelegate([In] uint[] inAddr, [Out] uint[] outAddr);


    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int ipVersion, TcpTableClass tableClass, uint reserved = 0);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(nint table, ref int size, bool order, int ipVersion, UdpTableClass tableClass, uint reserved = 0);

    private enum TcpTableClass
    {
        OwnerPidAll = 5
    }

    private enum UdpTableClass
    {
        OwnerPid = 1
    }

    private const int AddressFamilyInterNetwork = 2;
    private const int AddressFamilyInterNetworkV6 = 23;
    private const uint NoError = 0;
    private const uint ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] LocalPort;
        public uint RemoteAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] RemotePort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;
        public uint RemoteScopeId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] RemotePort;
        public uint State;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdpRowOwnerPid
    {
        public uint LocalAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] LocalPort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] LocalPort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinDivertDataSocket
    {
        public ulong EndpointId;
        public ulong ParentEndpointId;
        public uint ProcessId;
        public uint LocalAddr0;
        public uint LocalAddr1;
        public uint LocalAddr2;
        public uint LocalAddr3;
        public uint RemoteAddr0;
        public uint RemoteAddr1;
        public uint RemoteAddr2;
        public uint RemoteAddr3;
        public ushort LocalPort;
        public ushort RemotePort;
        public byte Protocol;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinDivertAddressSocket
    {
        public long Timestamp;
        public ulong LayerEventAndFlags;
        public WinDivertDataSocket Socket;
    }

    private readonly record struct FlowKey(byte Protocol, string SourceIp, ushort SourcePort, string DestinationIp, ushort DestinationPort);

    private readonly object _syncRoot = new();
    private readonly HashSet<uint> _monitoredProcessIds = [];
    private readonly HashSet<ushort> _localProxyPorts = [];
    private readonly Dictionary<FlowKey, uint> _trackedFlows = [];
    private CancellationTokenSource? _loopCts;
    private Task? _networkLoopTask;
    private Task? _socketLoopTask;
    private nint _dllHandle;
    private nint _divertHandle;
    private nint _socketHandle;
    private WinDivertOpenDelegate? _open;
    private WinDivertRecvDelegate? _recv;
    private WinDivertSendDelegate? _send;
    private WinDivertHelperNtohIPv6AddressDelegate? _ntohIpv6Address;
    private WinDivertCloseDelegate? _close;
    private bool _isInitialized;
    private bool _isRunning;
    private string _activeFilter = DefaultFilter;
    private string _lastError = string.Empty;
    private long _loopIterationCount;
    private long _packetReceiveCount;
    private long _packetSendCount;
    private long _socketEventCount;
    private long _matchedSocketEventCount;
    private long _matchedPacketCount;
    private long _matchedByteCount;
    private long _unmatchedPacketCount;
    private uint _lastMatchedProcessId;
    private uint _lastPacketProcessId;
    private uint _lastSocketProcessId;
    private uint _lastSocketEventCode;
    private string _lastTrackedSocketSummary = string.Empty;
    private string _lastUnmatchedPacketSummary = string.Empty;
    private string _lastUnmatchedReason = string.Empty;

    public void UpdateRuntimeContext(IEnumerable<uint> processIds, IEnumerable<ushort> localProxyPorts)
    {
        lock (_syncRoot)
        {
            _monitoredProcessIds.Clear();
            foreach (var pid in processIds.Where(pid => pid > 0).Distinct())
            {
                _monitoredProcessIds.Add(pid);
            }

            _localProxyPorts.Clear();
            foreach (var port in localProxyPorts.Where(port => port > 0).Distinct())
            {
                _localProxyPorts.Add(port);
            }

            var staleKeys = _trackedFlows
                .Where(pair => !_monitoredProcessIds.Contains(pair.Value))
                .Select(pair => pair.Key)
                .ToArray();

            foreach (var key in staleKeys)
            {
                _trackedFlows.Remove(key);
            }
        }
    }

    public WinDivertRuntimeStatus GetStatus()
    {
        var (dllPath, driverPath, roots) = ResolveRuntimeFiles();

        lock (_syncRoot)
        {
            return new WinDivertRuntimeStatus
            {
                DllPresent = !string.IsNullOrWhiteSpace(dllPath),
                DriverFilePresent = !string.IsNullOrWhiteSpace(driverPath),
                DllLoaded = _dllHandle != 0,
                IsInitialized = _isInitialized,
                IsRunning = _isRunning,
                HandleOpened = _divertHandle != 0 && _divertHandle != new nint(-1),
                SocketHandleOpened = _socketHandle != 0 && _socketHandle != new nint(-1),
                MonitoredProcessCount = _monitoredProcessIds.Count,
                TrackedFlowCount = _trackedFlows.Count,
                LoopIterationCount = _loopIterationCount,
                PacketReceiveCount = _packetReceiveCount,
                PacketSendCount = _packetSendCount,
                SocketEventCount = _socketEventCount,
                MatchedSocketEventCount = _matchedSocketEventCount,
                MatchedPacketCount = _matchedPacketCount,
                MatchedByteCount = _matchedByteCount,
                UnmatchedPacketCount = _unmatchedPacketCount,
                LocalProxyPortCount = _localProxyPorts.Count,
                LastMatchedProcessId = _lastMatchedProcessId,
                LastPacketProcessId = _lastPacketProcessId,
                LastSocketProcessId = _lastSocketProcessId,
                LastSocketEventCode = _lastSocketEventCode,
                ActiveFilter = _activeFilter,
                LastTrackedSocketSummary = _lastTrackedSocketSummary,
                LastUnmatchedPacketSummary = _lastUnmatchedPacketSummary,
                LastUnmatchedReason = _lastUnmatchedReason,
                DllFileName = string.IsNullOrWhiteSpace(dllPath) ? string.Empty : Path.GetFileName(dllPath),
                DriverFileName = string.IsNullOrWhiteSpace(driverPath) ? string.Empty : Path.GetFileName(driverPath),
                DllPath = dllPath,
                DriverPath = driverPath,
                SearchRootsDisplay = string.Join(" | ", roots),
                LastError = _lastError
            };
        }
    }

    public bool TryInitialize()
    {
        lock (_syncRoot)
        {
            var status = GetStatus();
            if (!status.DllPresent)
            {
                _lastError = $"未找到 WinDivert DLL。搜索目录: {status.SearchRootsDisplay}";
                _isInitialized = false;
                return false;
            }

            if (_dllHandle == 0)
            {
                if (!NativeLibrary.TryLoad(status.DllPath, out _dllHandle))
                {
                    _lastError = $"无法加载 {status.DllPath}";
                    _isInitialized = false;
                    return false;
                }

                try
                {
                    _open = Marshal.GetDelegateForFunctionPointer<WinDivertOpenDelegate>(NativeLibrary.GetExport(_dllHandle, "WinDivertOpen"));
                    _recv = Marshal.GetDelegateForFunctionPointer<WinDivertRecvDelegate>(NativeLibrary.GetExport(_dllHandle, "WinDivertRecv"));
                    _send = Marshal.GetDelegateForFunctionPointer<WinDivertSendDelegate>(NativeLibrary.GetExport(_dllHandle, "WinDivertSend"));
                    _close = Marshal.GetDelegateForFunctionPointer<WinDivertCloseDelegate>(NativeLibrary.GetExport(_dllHandle, "WinDivertClose"));
                    if (NativeLibrary.TryGetExport(_dllHandle, "WinDivertHelperNtohIPv6Address", out var ntohIpv6Ptr))
                    {
                        _ntohIpv6Address = Marshal.GetDelegateForFunctionPointer<WinDivertHelperNtohIPv6AddressDelegate>(ntohIpv6Ptr);
                    }
                }
                catch (Exception ex)
                {
                    _lastError = $"WinDivert 导出函数解析失败: {ex.Message}";
                    _isInitialized = false;
                    return false;
                }
            }

            _isInitialized = true;
            _lastError = status.DriverFilePresent
                ? string.Empty
                : $"已加载 {status.DllFileName}，但未检测到驱动文件。搜索目录: {status.SearchRootsDisplay}";
            return true;
        }
    }

    public bool Start(string filter = DefaultFilter)
    {
        lock (_syncRoot)
        {
            if (!_isInitialized && !TryInitialize())
            {
                _isRunning = false;
                return false;
            }

            if (_open is null || _recv is null || _send is null || _close is null)
            {
                _lastError = "WinDivert 运行时尚未完成函数绑定。";
                _isRunning = false;
                return false;
            }

            if (_isRunning)
            {
                return true;
            }

            ResetRuntimeCountersUnsafe();
            _activeFilter = string.IsNullOrWhiteSpace(filter) ? DefaultFilter : filter;
            _divertHandle = _open(_activeFilter, 0, 0, WindivertFlagSniff);
            if (_divertHandle == 0 || _divertHandle == new nint(-1))
            {
                _lastError = "WinDivertOpen(network) 调用失败，可能缺少管理员权限、驱动未安装，或过滤器非法。";
                _divertHandle = 0;
                _isRunning = false;
                return false;
            }

            _loopCts = new CancellationTokenSource();
            _networkLoopTask = Task.Run(() => RunNetworkLoop(_loopCts.Token));
            _socketLoopTask = null;
            _isRunning = true;
            _lastError = string.Empty;
            return true;
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? networkTask;
        Task? socketTask;

        lock (_syncRoot)
        {
            cts = _loopCts;
            networkTask = _networkLoopTask;
            socketTask = _socketLoopTask;
            _loopCts = null;
            _networkLoopTask = null;
            _socketLoopTask = null;
            _isRunning = false;
        }

        cts?.Cancel();
        CloseHandles();

        try
        {
            networkTask?.Wait(TimeSpan.FromSeconds(2));
            socketTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }
    }

    private void RunNetworkLoop(CancellationToken cancellationToken)
    {
        var packetBuffer = Marshal.AllocHGlobal(DefaultPacketBufferSize);
        var addressBuffer = Marshal.AllocHGlobal(128);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                nint handle;
                WinDivertRecvDelegate? recv;

                lock (_syncRoot)
                {
                    handle = _divertHandle;
                    recv = _recv;
                    _loopIterationCount++;
                }

                if (handle == 0 || recv is null)
                {
                    break;
                }

                if (!recv(handle, packetBuffer, DefaultPacketBufferSize, out var recvLen, addressBuffer))
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        lock (_syncRoot)
                        {
                            _lastError = "WinDivertRecv(network) 调用失败，接收循环已停止。";
                            _isRunning = false;
                        }
                    }

                    break;
                }

                lock (_syncRoot)
                {
                    _packetReceiveCount++;
                }

                if (recvLen > 0)
                {
                    if (TryResolvePacketProcessId(packetBuffer, recvLen, out var matchedPid, out var packetSummary, out var unmatchedReason))
                    {
                        lock (_syncRoot)
                        {
                            _matchedPacketCount++;
                            _matchedByteCount += recvLen;
                            _lastPacketProcessId = matchedPid;
                        }
                    }
                    else
                    {
                        lock (_syncRoot)
                        {
                            _unmatchedPacketCount++;
                            _lastUnmatchedPacketSummary = packetSummary;
                            _lastUnmatchedReason = unmatchedReason;
                        }
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(packetBuffer);
            Marshal.FreeHGlobal(addressBuffer);
        }
    }

    private void RunSocketLoop(CancellationToken cancellationToken)
    {
        var addressBuffer = Marshal.AllocHGlobal(Marshal.SizeOf<WinDivertAddressSocket>());

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                nint handle;
                WinDivertRecvDelegate? recv;

                lock (_syncRoot)
                {
                    handle = _socketHandle;
                    recv = _recv;
                }

                if (handle == 0 || recv is null)
                {
                    break;
                }

                if (!recv(handle, 0, 0, out _, addressBuffer))
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        lock (_syncRoot)
                        {
                            _lastError = "WinDivertRecv(socket) 调用失败，Socket 监听已停止。";
                        }
                    }

                    break;
                }

                var address = Marshal.PtrToStructure<WinDivertAddressSocket>(addressBuffer);
                var eventCode = (uint)((address.LayerEventAndFlags >> 8) & 0xFF);

                lock (_syncRoot)
                {
                    _socketEventCount++;
                    _lastSocketEventCode = eventCode;
                    _lastSocketProcessId = address.Socket.ProcessId;

                    if ((eventCode == 4 || eventCode == 6) && _monitoredProcessIds.Contains(address.Socket.ProcessId))
                    {
                        AddTrackedFlowUnsafe(address.Socket);
                        _lastTrackedSocketSummary = DescribeSocket(address.Socket);
                        _matchedSocketEventCount++;
                        _lastMatchedProcessId = address.Socket.ProcessId;
                    }
                    else if (eventCode == 7)
                    {
                        RemoveTrackedFlowUnsafe(address.Socket);
                        if (_monitoredProcessIds.Contains(address.Socket.ProcessId))
                        {
                            _matchedSocketEventCount++;
                            _lastMatchedProcessId = address.Socket.ProcessId;
                        }
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(addressBuffer);
        }
    }

    private bool TryResolvePacketProcessId(nint packetBuffer, uint recvLen, out uint processId, out string packetSummary, out string unmatchedReason)
    {
        processId = 0;
        packetSummary = string.Empty;
        unmatchedReason = string.Empty;
        var headerLength = (int)Math.Min(recvLen, 80u);
        if (headerLength < 20)
        {
            unmatchedReason = "报文头长度不足";
            return false;
        }

        var buffer = new byte[headerLength];
        Marshal.Copy(packetBuffer, buffer, 0, headerLength);
        var version = buffer[0] >> 4;

        if (version == 4)
        {
            var ipHeaderLength = (buffer[0] & 0x0F) * 4;
            if (ipHeaderLength < 20 || headerLength < ipHeaderLength + 4)
            {
                unmatchedReason = "IPv4 报文头不完整";
                return false;
            }

            var protocol = buffer[9];
            if (protocol is not (byte)6 and not (byte)17)
            {
                unmatchedReason = $"协议 {protocol} 当前未参与映射";
                return false;
            }

            var sourceIp = new IPAddress(buffer[12..16]).ToString();
            var destinationIp = new IPAddress(buffer[16..20]).ToString();
            var transportHeader = buffer.AsSpan(ipHeaderLength);
            var sourcePort = BinaryPrimitives.ReadUInt16BigEndian(transportHeader[..2]);
            var destinationPort = BinaryPrimitives.ReadUInt16BigEndian(transportHeader.Slice(2, 2));
            packetSummary = $"IPv4/{protocol} {sourceIp}:{sourcePort} -> {destinationIp}:{destinationPort}";
            return TryResolveTrackedFlow(protocol, sourceIp, sourcePort, destinationIp, destinationPort, out processId, out unmatchedReason);
        }

        if (version == 6)
        {
            if (headerLength < 44)
            {
                unmatchedReason = "IPv6 报文头不完整";
                return false;
            }

            var protocol = buffer[6];
            if (protocol is not (byte)6 and not (byte)17)
            {
                unmatchedReason = $"协议 {protocol} 当前未参与映射";
                return false;
            }

            var sourceIp = new IPAddress(buffer[8..24]).ToString();
            var destinationIp = new IPAddress(buffer[24..40]).ToString();
            var transportHeader = buffer.AsSpan(40);
            var sourcePort = BinaryPrimitives.ReadUInt16BigEndian(transportHeader[..2]);
            var destinationPort = BinaryPrimitives.ReadUInt16BigEndian(transportHeader.Slice(2, 2));
            packetSummary = $"IPv6/{protocol} {sourceIp}:{sourcePort} -> {destinationIp}:{destinationPort}";
            return TryResolveTrackedFlow(protocol, sourceIp, sourcePort, destinationIp, destinationPort, out processId, out unmatchedReason);
        }

        unmatchedReason = $"未知 IP 版本 {version}";
        return false;
    }

    private bool TryResolveTrackedFlow(byte protocol, string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, out uint processId, out string unmatchedReason)
    {
        processId = 0;
        unmatchedReason = string.Empty;

        foreach (var src in NormalizeIpCandidates(sourceIp))
        {
            foreach (var dst in NormalizeIpCandidates(destinationIp))
            {
                foreach (var srcPort in NormalizePortCandidates(sourcePort))
                {
                    foreach (var dstPort in NormalizePortCandidates(destinationPort))
                    {
                        var key = new FlowKey(protocol, src, srcPort, dst, dstPort);
                        lock (_syncRoot)
                        {
                            if (_trackedFlows.TryGetValue(key, out processId))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
        }

        if (TryResolvePacketFromSystemTables(protocol, sourceIp, sourcePort, destinationIp, destinationPort, out processId, out unmatchedReason))
        {
            return true;
        }

        lock (_syncRoot)
        {
            if (_trackedFlows.Count > 0)
            {
                unmatchedReason = "找不到匹配的 SOCKET 连接 5 元组";
            }
            else if (_localProxyPorts.Contains(sourcePort) || _localProxyPorts.Contains(destinationPort))
            {
                var port = _localProxyPorts.Contains(sourcePort) ? sourcePort : destinationPort;
                unmatchedReason = $"命中本地代理端口 {port}，系统连接表也未回查到受控 PID";
            }
            else if (string.IsNullOrWhiteSpace(unmatchedReason))
            {
                unmatchedReason = protocol == 6 ? "系统 TCP 连接表未找到对应 PID" : "系统 UDP/QUIC 连接表未找到对应 PID";
            }
        }

        return false;
    }

    private bool TryResolvePacketFromSystemTables(byte protocol, string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, out uint processId, out string unmatchedReason)
    {
        processId = 0;
        unmatchedReason = string.Empty;

        var matched = protocol switch
        {
            6 => TryResolveTcpFromTables(sourceIp, sourcePort, destinationIp, destinationPort, out processId),
            17 => TryResolveUdpFromTables(sourceIp, sourcePort, destinationIp, destinationPort, out processId),
            _ => false
        };

        if (!matched)
        {
            unmatchedReason = protocol == 6 ? "系统 TCP 连接表未找到对应 PID" : "系统 UDP/QUIC 连接表未找到对应 PID";
            return false;
        }

        lock (_syncRoot)
        {
            if (_monitoredProcessIds.Contains(processId))
            {
                _trackedFlows[new FlowKey(protocol, sourceIp, sourcePort, destinationIp, destinationPort)] = processId;
                _trackedFlows[new FlowKey(protocol, destinationIp, destinationPort, sourceIp, sourcePort)] = processId;
                return true;
            }
        }
        unmatchedReason = $"系统连接表命中了 PID={processId}，但该 PID 不在当前受控集合中";
        return false;
    }

    private bool TryResolveTcpFromTables(string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, out uint processId)
    {
        processId = 0;
        foreach (var row in ReadTcp4Rows())
        {
            foreach (var localPort in ReadPortCandidates(row.LocalPort))
            {
                foreach (var remotePort in ReadPortCandidates(row.RemotePort))
                {
                    foreach (var localIp in BuildIpv4Candidates(row.LocalAddr))
                    {
                        foreach (var remoteIp in BuildIpv4Candidates(row.RemoteAddr))
                        {
                            if (MatchesConnection(localIp, localPort, remoteIp, remotePort, sourceIp, sourcePort, destinationIp, destinationPort))
                            {
                                processId = row.OwningPid;
                                return true;
                            }
                        }
                    }
                }
            }
        }

        foreach (var row in ReadTcp6Rows())
        {
            var localIp = NormalizeIp(new IPAddress(row.LocalAddr).ToString());
            var remoteIp = NormalizeIp(new IPAddress(row.RemoteAddr).ToString());
            foreach (var localPort in ReadPortCandidates(row.LocalPort))
            {
                foreach (var remotePort in ReadPortCandidates(row.RemotePort))
                {
                    if (MatchesConnection(localIp, localPort, remoteIp, remotePort, NormalizeIp(sourceIp), sourcePort, NormalizeIp(destinationIp), destinationPort))
                    {
                        processId = row.OwningPid;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private bool TryResolveUdpFromTables(string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, out uint processId)
    {
        processId = 0;
        foreach (var row in ReadUdp4Rows())
        {
            foreach (var localPort in ReadPortCandidates(row.LocalPort))
            {
                foreach (var localIp in BuildIpv4Candidates(row.LocalAddr))
                {
                    if (MatchesUdpLocal(localIp, localPort, sourceIp, sourcePort, destinationIp, destinationPort))
                    {
                        processId = row.OwningPid;
                        return true;
                    }
                }
            }
        }

        foreach (var row in ReadUdp6Rows())
        {
            var localIp = NormalizeIp(new IPAddress(row.LocalAddr).ToString());
            foreach (var localPort in ReadPortCandidates(row.LocalPort))
            {
                if (MatchesUdpLocal(localIp, localPort, NormalizeIp(sourceIp), sourcePort, NormalizeIp(destinationIp), destinationPort))
                {
                    processId = row.OwningPid;
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> BuildIpv4Candidates(uint address)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            new IPAddress(address).ToString(),
            new IPAddress(BinaryPrimitives.ReverseEndianness(address)).ToString()
        };

        var bytes = BitConverter.GetBytes(address);
        candidates.Add(new IPAddress(bytes).ToString());
        Array.Reverse(bytes);
        candidates.Add(new IPAddress(bytes).ToString());
        return candidates;
    }

    private static bool MatchesConnection(string localIp, ushort localPort, string remoteIp, ushort remotePort, string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort)
    {
        var normalizedLocal = NormalizeIp(localIp);
        var normalizedRemote = NormalizeIp(remoteIp);
        var normalizedSource = NormalizeIp(sourceIp);
        var normalizedDestination = NormalizeIp(destinationIp);

        return (string.Equals(normalizedLocal, normalizedSource, StringComparison.OrdinalIgnoreCase) &&
                localPort == sourcePort &&
                string.Equals(normalizedRemote, normalizedDestination, StringComparison.OrdinalIgnoreCase) &&
                remotePort == destinationPort) ||
               (string.Equals(normalizedLocal, normalizedDestination, StringComparison.OrdinalIgnoreCase) &&
                localPort == destinationPort &&
                string.Equals(normalizedRemote, normalizedSource, StringComparison.OrdinalIgnoreCase) &&
                remotePort == sourcePort) ||
               (IsLoopback(normalizedLocal) && localPort == sourcePort) ||
               (IsLoopback(normalizedLocal) && localPort == destinationPort);
    }

    private static bool MatchesUdpLocal(string localIp, ushort localPort, string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort)
    {
        var normalizedLocal = NormalizeIp(localIp);
        var normalizedSource = NormalizeIp(sourceIp);
        var normalizedDestination = NormalizeIp(destinationIp);

        return (string.Equals(normalizedLocal, normalizedSource, StringComparison.OrdinalIgnoreCase) && localPort == sourcePort) ||
               (string.Equals(normalizedLocal, normalizedDestination, StringComparison.OrdinalIgnoreCase) && localPort == destinationPort) ||
               (IsLoopback(normalizedLocal) && localPort == sourcePort) ||
               (IsLoopback(normalizedLocal) && localPort == destinationPort);
    }

    private static bool IsLoopback(string ip)
    {
        return string.Equals(ip, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ip, "::1", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeIp(string ip)
    {
        if (!IPAddress.TryParse(ip, out var address))
        {
            return ip;
        }

        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
    }

    private static IEnumerable<ushort> ReadPortCandidates(byte[] bytes)
    {
        var candidates = new HashSet<ushort>();
        if (bytes.Length >= 2)
        {
            candidates.Add(BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(0, 2)));
            candidates.Add(BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(0, 2)));
        }

        if (bytes.Length >= 4)
        {
            candidates.Add(BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2, 2)));
            candidates.Add(BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2, 2)));
        }

        candidates.Remove(0);
        return candidates;
    }

    private static ushort ReadPort(byte[] bytes)
    {
        return bytes.Length >= 2 ? BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(0, 2)) : (ushort)0;
    }

    private static IEnumerable<MibTcpRowOwnerPid> ReadTcp4Rows()
    {
        return ReadTable(AddressFamilyInterNetwork, TcpTableClass.OwnerPidAll, static ptr => Marshal.PtrToStructure<MibTcpRowOwnerPid>(ptr), Marshal.SizeOf<MibTcpRowOwnerPid>());
    }

    private static IEnumerable<MibTcp6RowOwnerPid> ReadTcp6Rows()
    {
        return ReadTable(AddressFamilyInterNetworkV6, TcpTableClass.OwnerPidAll, static ptr => Marshal.PtrToStructure<MibTcp6RowOwnerPid>(ptr), Marshal.SizeOf<MibTcp6RowOwnerPid>());
    }

    private static IEnumerable<MibUdpRowOwnerPid> ReadUdp4Rows()
    {
        return ReadUdpTable(AddressFamilyInterNetwork, UdpTableClass.OwnerPid, static ptr => Marshal.PtrToStructure<MibUdpRowOwnerPid>(ptr), Marshal.SizeOf<MibUdpRowOwnerPid>());
    }

    private static IEnumerable<MibUdp6RowOwnerPid> ReadUdp6Rows()
    {
        return ReadUdpTable(AddressFamilyInterNetworkV6, UdpTableClass.OwnerPid, static ptr => Marshal.PtrToStructure<MibUdp6RowOwnerPid>(ptr), Marshal.SizeOf<MibUdp6RowOwnerPid>());
    }

    private static IEnumerable<T> ReadTable<T>(int family, TcpTableClass tableClass, Func<nint, T> rowReader, int rowSize)
    {
        var size = 0;
        var result = GetExtendedTcpTable(0, ref size, false, family, tableClass, 0);
        if (result != ErrorInsufficientBuffer || size <= 0)
        {
            yield break;
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            result = GetExtendedTcpTable(buffer, ref size, false, family, tableClass, 0);
            if (result != NoError)
            {
                yield break;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowPtr = buffer + sizeof(int);
            for (var i = 0; i < count; i++)
            {
                yield return rowReader(rowPtr + i * rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static IEnumerable<T> ReadUdpTable<T>(int family, UdpTableClass tableClass, Func<nint, T> rowReader, int rowSize)
    {
        var size = 0;
        var result = GetExtendedUdpTable(0, ref size, false, family, tableClass, 0);
        if (result != ErrorInsufficientBuffer || size <= 0)
        {
            yield break;
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            result = GetExtendedUdpTable(buffer, ref size, false, family, tableClass, 0);
            if (result != NoError)
            {
                yield break;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowPtr = buffer + sizeof(int);
            for (var i = 0; i < count; i++)
            {
                yield return rowReader(rowPtr + i * rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void AddTrackedFlowUnsafe(WinDivertDataSocket socket)
    {
        foreach (var key in EnumerateSocketKeys(socket))
        {
            _trackedFlows[key] = socket.ProcessId;
        }
    }

    private void RemoveTrackedFlowUnsafe(WinDivertDataSocket socket)
    {
        foreach (var key in EnumerateSocketKeys(socket))
        {
            _trackedFlows.Remove(key);
        }
    }

    private IEnumerable<FlowKey> EnumerateSocketKeys(WinDivertDataSocket socket)
    {
        var localIps = BuildIpVariants(socket.LocalAddr0, socket.LocalAddr1, socket.LocalAddr2, socket.LocalAddr3);
        var remoteIps = BuildIpVariants(socket.RemoteAddr0, socket.RemoteAddr1, socket.RemoteAddr2, socket.RemoteAddr3);

        foreach (var localIp in localIps)
        {
            foreach (var remoteIp in remoteIps)
            {
                foreach (var localPort in NormalizePortCandidates(socket.LocalPort))
                {
                    foreach (var remotePort in NormalizePortCandidates(socket.RemotePort))
                    {
                        yield return new FlowKey(socket.Protocol, localIp, localPort, remoteIp, remotePort);
                        yield return new FlowKey(socket.Protocol, remoteIp, remotePort, localIp, localPort);
                    }
                }
            }
        }
    }

    private IEnumerable<string> BuildIpVariants(uint a0, uint a1, uint a2, uint a3)
    {
        var littleEndianBytes = BuildBytes(a0, a1, a2, a3, reversePerUInt32: false);
        var bigEndianBytes = BuildBytes(a0, a1, a2, a3, reversePerUInt32: true);
        var hostOrderBytes = ConvertToHostOrderBytes(bigEndianBytes);
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddIpCandidate(candidates, littleEndianBytes);
        AddIpCandidate(candidates, bigEndianBytes);
        AddIpCandidate(candidates, hostOrderBytes);
        return candidates;
    }

    private static void AddIpCandidate(ISet<string> candidates, byte[] bytes)
    {
        var address = new IPAddress(bytes);
        candidates.Add(address.ToString());

        if (address.IsIPv4MappedToIPv6)
        {
            candidates.Add(address.MapToIPv4().ToString());
        }

        if (TryExtractEmbeddedIPv4(bytes, out var embeddedIpv4))
        {
            candidates.Add(embeddedIpv4);
        }
    }

    private static IEnumerable<ushort> NormalizePortCandidates(ushort port)
    {
        var swapped = BinaryPrimitives.ReverseEndianness(port);
        return swapped == port ? [port] : [port, swapped];
    }

    private static IEnumerable<string> NormalizeIpCandidates(string ipText)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ipText };
        if (!IPAddress.TryParse(ipText, out var address))
        {
            return candidates;
        }

        candidates.Add(address.ToString());
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            candidates.Add(address.MapToIPv6().ToString());
            candidates.Add($"::ffff:{address}");
        }
        else if (address.IsIPv4MappedToIPv6)
        {
            candidates.Add(address.MapToIPv4().ToString());
        }

        return candidates;
    }

    private static bool TryExtractEmbeddedIPv4(byte[] bytes, out string ipv4)
    {
        ipv4 = string.Empty;
        if (bytes.Length != 16)
        {
            return false;
        }

        if (!bytes.Take(10).All(b => b == 0) || bytes[10] != 0xFF || bytes[11] != 0xFF)
        {
            return false;
        }

        ipv4 = new IPAddress(bytes[12..16]).ToString();
        return true;
    }


    private byte[] ConvertToHostOrderBytes(byte[] networkOrderBytes)
    {
        if (_ntohIpv6Address is null || networkOrderBytes.Length != 16)
        {
            return networkOrderBytes;
        }

        var input = new uint[4];
        var output = new uint[4];
        Buffer.BlockCopy(networkOrderBytes, 0, input, 0, 16);
        _ntohIpv6Address(input, output);
        var result = new byte[16];
        Buffer.BlockCopy(output, 0, result, 0, 16);
        return result;
    }

    private static byte[] BuildBytes(uint a0, uint a1, uint a2, uint a3, bool reversePerUInt32)
    {
        var values = new[] { a0, a1, a2, a3 };
        var bytes = new byte[16];
        for (var i = 0; i < values.Length; i++)
        {
            var segment = BitConverter.GetBytes(values[i]);
            if (reversePerUInt32)
            {
                Array.Reverse(segment);
            }

            Buffer.BlockCopy(segment, 0, bytes, i * 4, 4);
        }

        return bytes;
    }


    private string DescribeSocket(WinDivertDataSocket socket)
    {
        var localIp = BuildIpVariants(socket.LocalAddr0, socket.LocalAddr1, socket.LocalAddr2, socket.LocalAddr3).FirstOrDefault() ?? string.Empty;
        var remoteIp = BuildIpVariants(socket.RemoteAddr0, socket.RemoteAddr1, socket.RemoteAddr2, socket.RemoteAddr3).FirstOrDefault() ?? string.Empty;
        return $"P{socket.Protocol} {localIp}:{socket.LocalPort} -> {remoteIp}:{socket.RemotePort} PID={socket.ProcessId}";
    }
    private void ResetRuntimeCountersUnsafe()
    {
        _loopIterationCount = 0;
        _packetReceiveCount = 0;
        _packetSendCount = 0;
        _socketEventCount = 0;
        _matchedSocketEventCount = 0;
        _matchedPacketCount = 0;
        _matchedByteCount = 0;
        _lastMatchedProcessId = 0;
        _unmatchedPacketCount = 0;
        _lastPacketProcessId = 0;
        _lastSocketProcessId = 0;
        _lastSocketEventCode = 0;
        _trackedFlows.Clear();
        _lastTrackedSocketSummary = string.Empty;
        _lastUnmatchedPacketSummary = string.Empty;
        _lastUnmatchedReason = string.Empty;
    }

    private (string dllPath, string driverPath, List<string> roots) ResolveRuntimeFiles()
    {
        var roots = GetSearchRoots();
        var dllPath = roots.SelectMany(root => DllCandidates.Select(candidate => Path.Combine(root, candidate))).FirstOrDefault(File.Exists) ?? string.Empty;
        var driverPath = roots.SelectMany(root => DriverCandidates.Select(candidate => Path.Combine(root, candidate))).FirstOrDefault(File.Exists) ?? string.Empty;
        return (dllPath, driverPath, roots);
    }

    private static List<string> GetSearchRoots()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var archFolder = Environment.Is64BitProcess ? "x64" : "x86";
        var roots = new List<string>
        {
            baseDirectory,
            Path.Combine(baseDirectory, "WinDivert"),
            Path.Combine(baseDirectory, "WinDivert", archFolder)
        };

        roots.Add(Path.Combine(baseDirectory, "WinDivert", Environment.Is64BitProcess ? "x86" : "x64"));
        return roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void CloseHandles()
    {
        lock (_syncRoot)
        {
            CloseHandleUnsafe(ref _socketHandle);
            CloseHandleUnsafe(ref _divertHandle);
        }
    }

    private void CloseHandleUnsafe(ref nint handle)
    {
        if (handle == 0 || _close is null)
        {
            return;
        }

        _close(handle);
        handle = 0;
    }
}

