using WpfApp1.Models;

namespace WpfApp1.Services;

public sealed class HomeDiagnosticsService
{
    private readonly WinDivertRuntimeService _runtimeService = new();

    public HomeDiagnosticsSnapshot Build(
        bool isRuntimeEnabled,
        IReadOnlyCollection<RuleEntry> rules,
        IReadOnlyCollection<ProxyEndpoint> proxies,
        IReadOnlyCollection<WindowProxyGroup> proxyGroups)
    {
        var runtimeStatus = _runtimeService.GetStatus();
        return Build(isRuntimeEnabled, rules, proxies, proxyGroups, runtimeStatus);
    }

    public HomeDiagnosticsSnapshot Build(
        bool isRuntimeEnabled,
        IReadOnlyCollection<RuleEntry> rules,
        IReadOnlyCollection<ProxyEndpoint> proxies,
        IReadOnlyCollection<WindowProxyGroup> proxyGroups,
        WinDivertRuntimeStatus runtimeStatus)
    {
        var enabledRules = rules.Count(rule => rule.Enabled);
        var enabledProxies = proxies.Count(proxy => proxy.Enabled);

        var driverStatus = !runtimeStatus.DllPresent
            ? "未检测到"
            : runtimeStatus.IsRunning
                ? (runtimeStatus.HandleOpened ? "收发循环中" : "启动中")
                : runtimeStatus.IsInitialized
                    ? (runtimeStatus.HandleOpened ? "句柄已打开" : "已初始化")
                    : runtimeStatus.DllLoaded
                        ? "已加载 DLL"
                        : "文件已就绪";

        var driverHint = !runtimeStatus.DllPresent
            ? $"未找到 WinDivert 运行文件。搜索目录: {runtimeStatus.SearchRootsDisplay}"
            : !string.IsNullOrWhiteSpace(runtimeStatus.LastError)
                ? runtimeStatus.LastError
                : runtimeStatus.DriverFilePresent
                    ? $"DLL: {runtimeStatus.DllPath} | SYS: {runtimeStatus.DriverPath} | Filter: {runtimeStatus.ActiveFilter} | PID集合: {runtimeStatus.MonitoredProcessCount} | 跟踪流: {runtimeStatus.TrackedFlowCount} | Socket事件: {runtimeStatus.SocketEventCount} | Socket命中: {runtimeStatus.MatchedSocketEventCount} | 包命中: {runtimeStatus.MatchedPacketCount} | 命中字节: {runtimeStatus.MatchedByteCount} | 最近SocketPID: {runtimeStatus.LastSocketProcessId} | 最近包PID: {runtimeStatus.LastPacketProcessId}"
                    : $"已检测到 {runtimeStatus.DllPath}，但未检测到驱动文件。搜索目录: {runtimeStatus.SearchRootsDisplay}";

        var runtimeLabel = isRuntimeEnabled ? "运行中" : "已关闭";
        var runtimeHint = isRuntimeEnabled
            ? (runtimeStatus.IsRunning ? "WinDivert 已进入 SOCKET 连接跟踪和流量统计阶段，规则引擎与日志可看到命中流量。" : "全局开关已打开，但 WinDivert 运行时尚未成功启动。")
            : "全局开关关闭时，不会执行规则匹配和代理转发。";
        var ruleEngineStatus = !isRuntimeEnabled
            ? "待机"
            : enabledRules > 0 ? "已启用" : "空配置";
        var proxyServiceStatus = !isRuntimeEnabled
            ? "待机"
            : enabledProxies > 0 ? "已启用" : "无可用代理";

        return new HomeDiagnosticsSnapshot
        {
            DriverStatus = driverStatus,
            DriverHint = driverHint,
            RuntimeStatus = runtimeLabel,
            RuntimeHint = runtimeHint,
            RuleEngineStatus = ruleEngineStatus,
            RuleEngineHint = $"总规则 {rules.Count} 条，已启用 {enabledRules} 条，当前受控 PID {runtimeStatus.MonitoredProcessCount} 个，跟踪流 {runtimeStatus.TrackedFlowCount} 条，命中流量包 {runtimeStatus.MatchedPacketCount} 个。",
            ProxyServiceStatus = proxyServiceStatus,
            ProxyServiceHint = $"总代理 {proxies.Count} 个，已启用 {enabledProxies} 个。",
            FakeIpStatus = runtimeStatus.IsRunning ? "Fake IP: 尚未接入，当前已完成连接与流量观测" : "Fake IP: 未接入",
            TotalRules = rules.Count,
            EnabledRules = enabledRules,
            TotalProxies = proxies.Count,
            EnabledProxies = enabledProxies,
            WindowRuleGroups = proxyGroups.Count,
            CheckedAt = DateTimeOffset.Now
        };
    }
}
