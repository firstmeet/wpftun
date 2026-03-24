using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using WpfApp1.Models;
using WpfApp1.Services;

namespace WpfApp1;

public partial class MainWindow : Window
{
    private readonly AppStateStore _appStateStore = new();
    private readonly HomeDiagnosticsService _homeDiagnosticsService = new();
    private readonly Dictionary<Guid, HighlightOverlayWindow> _highlightWindows = [];
    private readonly ProcessTreeMonitor _processTreeMonitor = new();
    private readonly DispatcherTimer _refreshTimer;
    private readonly ICollectionView _proxiesView;
    private readonly ICollectionView _rulesView;
    private readonly RuleProxyCoordinator _ruleProxyCoordinator = new();
    private readonly WinDivertRuntimeService _winDivertRuntimeService = new();
    private readonly WindowPickerService _windowPickerService = new();
    private RuleEntry? _editingRule;
    private ProxyEndpoint? _editingProxy;
    private bool _isRuntimeEnabled;
    private bool _isPicking;
    private long _lastLoggedFlowEventCount;
    private long _lastLoggedMatchedFlowCount;
    private long _lastLoggedMatchedPacketCount;
    private long _lastLoggedUnmatchedPacketCount;
    private long _lastLoggedMatchedByteCount;
    private Dictionary<uint, MonitoredProcessBinding> _monitoredProcessBindings = [];
    private string _lastMonitoredProcessSignature = string.Empty;
    private WindowSelection? _pendingWindowSelection;
    private string _proxySearchText = string.Empty;
    private string _proxyStatusFilter = "全部状态";
    private string _proxyTypeFilter = "全部类型";
    private string _ruleSearchText = string.Empty;
    private string _ruleStatusFilter = "全部状态";
    private string _ruleTypeFilter = "全部类型";

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        _rulesView = CollectionViewSource.GetDefaultView(Rules);
        _proxiesView = CollectionViewSource.GetDefaultView(Proxies);

        RuleMatchTypes.Add("ProcessName");
        RuleMatchTypes.Add("ProcessId");
        RuleMatchTypes.Add("WindowSeedPid");

        ProxyTypes.Add("HTTP");
        ProxyTypes.Add("HTTPS");
        ProxyTypes.Add("SOCKS5");

        BindInputs();
        BindFilterInputs();

        if (!LoadPersistedState())
        {
            SeedDefaultData();
            PersistState();
        }

        RefreshProxyBindings();

        if (_isRuntimeEnabled)
        {
            _winDivertRuntimeService.Start();
        }

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _refreshTimer.Tick += RefreshTimer_OnTick;
        _refreshTimer.Start();

        RulesDataGrid.ItemsSource = _rulesView;
        ProxiesDataGrid.ItemsSource = _proxiesView;
        RuntimeRouteStatsDataGrid.ItemsSource = RuntimeRouteStats;
        ApplyRuleFiltersAndSorting();
        ApplyProxyFiltersAndSorting();

        UpdateRuleEditorForType();
        UpdateHomeStatus();
        ShowHomeSection();
        UpdateStatus("就绪", "规则、代理和主页状态已加载。", false);
    }

    public ObservableCollection<RuleEntry> Rules { get; } = [];
    public ObservableCollection<ProxyEndpoint> Proxies { get; } = [];
    public ObservableCollection<WindowProxyGroup> ProxyGroups { get; } = [];
    public ObservableCollection<LogEntry> Logs { get; } = [];
    public ObservableCollection<RuntimeRouteStat> RuntimeRouteStats { get; } = [];
    public ObservableCollection<string> RuleMatchTypes { get; } = [];
    public ObservableCollection<string> ProxyTypes { get; } = [];

    private void SeedDefaultData()
    {
        var proxy = new ProxyEndpoint
        {
            Name = "默认 SOCKS5 节点",
            Type = "SOCKS5",
            Host = "127.0.0.1",
            Port = 1080,
            Enabled = true
        };

        Proxies.Add(proxy);

        Rules.Add(new RuleEntry
        {
            RuleName = "Chrome 进程名规则",
            MatchType = "ProcessName",
            MatchValue = "chrome.exe",
            ProxyName = proxy.Name,
            ProxyAddress = proxy.DisplayAddress,
            Enabled = true,
            CreatedAt = DateTimeOffset.Now
        });
    }

    private void BindInputs()
    {
        RuleTypeComboBox.ItemsSource = RuleMatchTypes;
        RuleTypeComboBox.SelectedIndex = 0;
        RuleProxyComboBox.ItemsSource = Proxies;
        RuleProxyComboBox.SelectedIndex = 0;
        ProxyTypeComboBox.ItemsSource = ProxyTypes;
        ProxyTypeComboBox.SelectedItem = "SOCKS5";
    }

    private void BindFilterInputs()
    {
        RuleStatusFilterComboBox.ItemsSource = new[] { "全部状态", "启用", "停用" };
        RuleStatusFilterComboBox.SelectedIndex = 0;

        var ruleTypeFilters = new List<string> { "全部类型" };
        ruleTypeFilters.AddRange(RuleMatchTypes);
        RuleTypeFilterComboBox.ItemsSource = ruleTypeFilters;
        RuleTypeFilterComboBox.SelectedIndex = 0;

        RuleSortComboBox.ItemsSource = new[] { "创建时间-新到旧", "创建时间-旧到新", "规则名称-AZ", "规则名称-ZA", "代理名称-AZ", "状态" };
        RuleSortComboBox.SelectedIndex = 0;

        ProxyStatusFilterComboBox.ItemsSource = new[] { "全部状态", "启用", "禁用" };
        ProxyStatusFilterComboBox.SelectedIndex = 0;

        var proxyTypeFilters = new List<string> { "全部类型" };
        proxyTypeFilters.AddRange(ProxyTypes);
        ProxyTypeFilterComboBox.ItemsSource = proxyTypeFilters;
        ProxyTypeFilterComboBox.SelectedIndex = 0;

        ProxySortComboBox.ItemsSource = new[] { "名称-AZ", "名称-ZA", "类型", "状态", "地址" };
        ProxySortComboBox.SelectedIndex = 0;
    }

    private void RefreshListViews()
    {
        ApplyRuleFiltersAndSorting();
        ApplyProxyFiltersAndSorting();
        _rulesView.Refresh();
        _proxiesView.Refresh();
    }

    private void RuleFilterTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyRuleFiltersAndSorting();
    }

    private void RuleFilterComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        ApplyRuleFiltersAndSorting();
    }

    private void RuleSortComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        ApplyRuleFiltersAndSorting();
    }

    private void ProxyFilterTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyProxyFiltersAndSorting();
    }

    private void ProxyFilterComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        ApplyProxyFiltersAndSorting();
    }

    private void ProxySortComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        ApplyProxyFiltersAndSorting();
    }

    private void ApplyRuleFiltersAndSorting()
    {
        var keyword = RuleSearchTextBox?.Text.Trim() ?? string.Empty;
        var statusFilter = RuleStatusFilterComboBox?.SelectedItem as string ?? "全部状态";
        var typeFilter = RuleTypeFilterComboBox?.SelectedItem as string ?? "全部类型";
        var sortFilter = RuleSortComboBox?.SelectedItem as string ?? "创建时间-新到旧";

        _rulesView.Filter = item =>
        {
            if (item is not RuleEntry rule)
            {
                return false;
            }

            var matchesKeyword = string.IsNullOrWhiteSpace(keyword) ||
                rule.RuleName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                rule.MatchValue.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                rule.ProxyName.Contains(keyword, StringComparison.OrdinalIgnoreCase);
            var matchesStatus = statusFilter == "全部状态" ||
                (statusFilter == "启用" && rule.Enabled) ||
                (statusFilter == "停用" && !rule.Enabled);
            var matchesType = typeFilter == "全部类型" || string.Equals(rule.MatchType, typeFilter, StringComparison.Ordinal);
            return matchesKeyword && matchesStatus && matchesType;
        };

        using (_rulesView.DeferRefresh())
        {
            _rulesView.SortDescriptions.Clear();
            switch (sortFilter)
            {
                case "创建时间-旧到新":
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.CreatedAt), ListSortDirection.Ascending));
                    break;
                case "规则名称-AZ":
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.RuleName), ListSortDirection.Ascending));
                    break;
                case "规则名称-ZA":
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.RuleName), ListSortDirection.Descending));
                    break;
                case "代理名称-AZ":
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.ProxyName), ListSortDirection.Ascending));
                    break;
                case "状态":
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.Enabled), ListSortDirection.Descending));
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.RuleName), ListSortDirection.Ascending));
                    break;
                default:
                    _rulesView.SortDescriptions.Add(new SortDescription(nameof(RuleEntry.CreatedAt), ListSortDirection.Descending));
                    break;
            }
        }

        _rulesView.Refresh();
    }

    private void ApplyProxyFiltersAndSorting()
    {
        var keyword = ProxySearchTextBox?.Text.Trim() ?? string.Empty;
        var statusFilter = ProxyStatusFilterComboBox?.SelectedItem as string ?? "全部状态";
        var typeFilter = ProxyTypeFilterComboBox?.SelectedItem as string ?? "全部类型";
        var sortFilter = ProxySortComboBox?.SelectedItem as string ?? "名称-AZ";

        _proxiesView.Filter = item =>
        {
            if (item is not ProxyEndpoint proxy)
            {
                return false;
            }

            var matchesKeyword = string.IsNullOrWhiteSpace(keyword) ||
                proxy.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                proxy.Host.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                proxy.DisplayAddress.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                proxy.AuthDisplay.Contains(keyword, StringComparison.OrdinalIgnoreCase);
            var matchesStatus = statusFilter == "全部状态" ||
                (statusFilter == "启用" && proxy.Enabled) ||
                (statusFilter == "禁用" && !proxy.Enabled);
            var matchesType = typeFilter == "全部类型" || string.Equals(proxy.Type, typeFilter, StringComparison.Ordinal);
            return matchesKeyword && matchesStatus && matchesType;
        };

        using (_proxiesView.DeferRefresh())
        {
            _proxiesView.SortDescriptions.Clear();
            switch (sortFilter)

            {
                case "名称-ZA":
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Name), ListSortDirection.Descending));
                    break;
                case "类型":
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Type), ListSortDirection.Ascending));
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Name), ListSortDirection.Ascending));
                    break;
                case "状态":
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Enabled), ListSortDirection.Descending));
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Name), ListSortDirection.Ascending));
                    break;
                case "地址":
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Host), ListSortDirection.Ascending));
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Port), ListSortDirection.Ascending));
                    break;
                default:
                    _proxiesView.SortDescriptions.Add(new SortDescription(nameof(ProxyEndpoint.Name), ListSortDirection.Ascending));
                    break;
            }
        }

        _proxiesView.Refresh();
    }
    private void RefreshRuleView()
    {
        ApplyRuleFiltersAndSorting();
    }

    private void RefreshProxyView()
    {
        ApplyProxyFiltersAndSorting();
    }
    private bool FilterRules(object item)
    {
        if (item is not RuleEntry rule)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_ruleSearchText) &&
            !rule.RuleName.Contains(_ruleSearchText, StringComparison.OrdinalIgnoreCase) &&
            !rule.MatchValue.Contains(_ruleSearchText, StringComparison.OrdinalIgnoreCase) &&
            !rule.ProxyName.Contains(_ruleSearchText, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (_ruleStatusFilter == "启用" && !rule.Enabled)
        {
            return false;
        }

        if (_ruleStatusFilter == "停用" && rule.Enabled)
        {
            return false;
        }

        if (_ruleTypeFilter != "全部" && !string.Equals(rule.MatchType, _ruleTypeFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private bool FilterProxies(object item)
    {
        if (item is not ProxyEndpoint proxy)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_proxySearchText) &&
            !proxy.Name.Contains(_proxySearchText, StringComparison.OrdinalIgnoreCase) &&
            !proxy.Type.Contains(_proxySearchText, StringComparison.OrdinalIgnoreCase) &&
            !proxy.Host.Contains(_proxySearchText, StringComparison.OrdinalIgnoreCase) &&
            !proxy.DisplayAddress.Contains(_proxySearchText, StringComparison.OrdinalIgnoreCase) &&
            !proxy.AuthDisplay.Contains(_proxySearchText, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (_proxyStatusFilter == "启用" && !proxy.Enabled)
        {
            return false;
        }

        if (_proxyStatusFilter == "禁用" && proxy.Enabled)
        {
            return false;
        }

        if (_proxyTypeFilter != "全部" && !string.Equals(proxy.Type, _proxyTypeFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private Dictionary<uint, MonitoredProcessBinding> ResolveMonitoredProcessBindings()
    {
        var bindings = new Dictionary<uint, MonitoredProcessBinding>();

        foreach (var rule in Rules.Where(rule => rule.Enabled))
        {
            switch (rule.MatchType)
            {
                case "ProcessId" when uint.TryParse(rule.MatchValue, out var pid):
                    AddBinding(bindings, pid, rule, ProcessTreeMonitor.TryGetProcessName(pid) ?? $"PID-{pid}");
                    break;
                case "ProcessName":
                    AddProcessesByName(bindings, rule);
                    break;
                case "WindowSeedPid" when uint.TryParse(rule.MatchValue, out var seedPid):
                    foreach (var trackedPid in _processTreeMonitor.GetTrackedProcessIds(seedPid))
                    {
                        AddBinding(bindings, trackedPid, rule, ProcessTreeMonitor.TryGetProcessName(trackedPid) ?? $"PID-{trackedPid}");
                    }
                    break;
            }
        }

        return bindings;
    }

    private static void AddProcessesByName(IDictionary<uint, MonitoredProcessBinding> bindings, RuleEntry rule)
    {
        var processName = rule.MatchValue.Trim();
        if (string.IsNullOrWhiteSpace(processName))
        {
            return;
        }

        if (processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            processName = Path.GetFileNameWithoutExtension(processName);
        }

        foreach (var process in Process.GetProcessesByName(processName))
        {
            try
            {
                AddBinding(bindings, (uint)process.Id, rule, process.ProcessName);
            }
            catch
            {
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private static void AddBinding(IDictionary<uint, MonitoredProcessBinding> bindings, uint pid, RuleEntry rule, string processName)
    {
        if (pid == 0 || bindings.ContainsKey(pid))
        {
            return;
        }

        bindings[pid] = new MonitoredProcessBinding
        {
            ProcessId = pid,
            ProcessName = processName,
            RuleName = rule.RuleName,
            MatchType = rule.MatchType,
            MatchValue = rule.MatchValue,
            ProxyName = rule.ProxyName,
            ProxyAddress = rule.ProxyAddress,
        };
    }

    private void SyncMonitoredProcessIds()
    {
        var bindings = ResolveMonitoredProcessBindings();
        var signature = string.Join(',', bindings.Keys.OrderBy(pid => pid));
        if (string.Equals(signature, _lastMonitoredProcessSignature, StringComparison.Ordinal))
        {
            _monitoredProcessBindings = bindings;
            _winDivertRuntimeService.UpdateRuntimeContext(_monitoredProcessBindings.Keys, Proxies.Where(proxy => proxy.Enabled).Select(proxy => (ushort)Math.Clamp(proxy.Port, 0, ushort.MaxValue)));
            return;
        }

        _monitoredProcessBindings = bindings;
        _lastMonitoredProcessSignature = signature;
        _winDivertRuntimeService.UpdateRuntimeContext(_monitoredProcessBindings.Keys, Proxies.Where(proxy => proxy.Enabled).Select(proxy => (ushort)Math.Clamp(proxy.Port, 0, ushort.MaxValue)));

        if (_monitoredProcessBindings.Count > 0)
        {
            var preview = string.Join("; ", _monitoredProcessBindings.Values.Take(5).Select(binding => $"PID={binding.ProcessId}/{binding.ProcessName}/{binding.RuleName}"));
            AddLog("Info", "RuleEngine", "受控 PID 集合已同步", $"当前共 {_monitoredProcessBindings.Count} 个 PID。{preview}");
        }
        else
        {
            AddLog("Info", "RuleEngine", "受控 PID 集合已同步", "当前没有启用中的可解析规则。");
        }
    }


    private bool LoadPersistedState()
    {
        var snapshot = _appStateStore.Load();
        if (snapshot is null)
        {
            return false;
        }

        ApplySnapshot(snapshot);
        RuntimeRouteStats.Clear();
        _lastMonitoredProcessSignature = string.Empty;
        return true;
    }

    private void ApplySnapshot(AppStateSnapshot snapshot)
    {
        _isRuntimeEnabled = snapshot.IsRuntimeEnabled;
        _editingRule = null;
        _editingProxy = null;
        _pendingWindowSelection = null;

        foreach (var overlay in _highlightWindows.Values.ToArray())
        {
            overlay.Close();
        }

        _highlightWindows.Clear();
        ProxyGroups.Clear();
        Proxies.Clear();
        Rules.Clear();

        foreach (var proxy in snapshot.Proxies)
        {
            Proxies.Add(new ProxyEndpoint
            {
                Name = proxy.Name,
                Type = proxy.Type,
                Host = proxy.Host,
                Port = proxy.Port,
                Username = proxy.Username,
                Password = proxy.Password,
                Enabled = proxy.Enabled
            });
        }

        foreach (var rule in snapshot.Rules)
        {
            Rules.Add(new RuleEntry
            {
                RuleName = rule.RuleName,
                MatchType = rule.MatchType,
                MatchValue = rule.MatchValue,
                ProxyName = rule.ProxyName,
                ProxyAddress = rule.ProxyAddress,
                Enabled = rule.Enabled,
                CreatedAt = rule.CreatedAt
            });
        }

        RefreshProxyBindings();
        ApplyRuleFiltersAndSorting();
        ApplyProxyFiltersAndSorting();
        RefreshRuleView();
        RefreshProxyView();
    }

    private void PersistState()
    {
        RefreshListViews();
        _appStateStore.Save(_isRuntimeEnabled, Proxies, Rules);
    }

    private void RefreshProxyBindings()
    {
        RuleProxyComboBox.ItemsSource = null;
        RuleProxyComboBox.ItemsSource = Proxies;

        if (RuleProxyComboBox.SelectedItem is ProxyEndpoint selectedProxy && Proxies.Contains(selectedProxy))
        {
            return;
        }

        RuleProxyComboBox.SelectedItem = Proxies.FirstOrDefault();
    }

    private void OpenAddProxyDialogButton_OnClick(object sender, RoutedEventArgs e)
    {
        _editingProxy = null;
        ResetProxyDialogFields();
        ProxyDialogTitleTextBlock.Text = "添加代理节点";
        ProxyDialogHintTextBlock.Text = "使用 Material Design 表单样式。账号和密码为可选项。";
        SaveProxyButton.Content = "保存代理";
        AddProxyDialogHost.IsOpen = true;
    }

    private void CloseAddProxyDialogButton_OnClick(object sender, RoutedEventArgs e)
    {
        AddProxyDialogHost.IsOpen = false;
    }

    private void HomeNavButton_OnClick(object sender, RoutedEventArgs e)
    {
        ShowHomeSection();
    }

    private void RulesNavButton_OnClick(object sender, RoutedEventArgs e)
    {
        ShowRulesSection();
    }

    private void ProxiesNavButton_OnClick(object sender, RoutedEventArgs e)
    {
        ShowProxiesSection();
    }

    private void LogsNavButton_OnClick(object sender, RoutedEventArgs e)
    {
        ShowLogsSection();
    }

    private void ShowHomeSection()
    {
        HomeSection.Visibility = Visibility.Visible;
        RulesSection.Visibility = Visibility.Collapsed;
        ProxiesSection.Visibility = Visibility.Collapsed;
        LogsSection.Visibility = Visibility.Collapsed;
        SectionTitleTextBlock.Text = "主页";
        SectionDescriptionTextBlock.Text = "查看驱动和服务状态，并执行全局开启/关闭。";
        ApplyNavState(HomeNavButton, true);
        ApplyNavState(RulesNavButton, false);
        ApplyNavState(ProxiesNavButton, false);
        ApplyNavState(LogsNavButton, false);
    }

    private void ShowRulesSection()
    {
        HomeSection.Visibility = Visibility.Collapsed;
        RulesSection.Visibility = Visibility.Visible;
        ProxiesSection.Visibility = Visibility.Collapsed;
        LogsSection.Visibility = Visibility.Collapsed;
        SectionTitleTextBlock.Text = "规则模块";
        SectionDescriptionTextBlock.Text = "管理匹配规则，并通过弹窗完成新增、编辑和窗口拾取。";
        ApplyNavState(HomeNavButton, false);
        ApplyNavState(RulesNavButton, true);
        ApplyNavState(ProxiesNavButton, false);
        ApplyNavState(LogsNavButton, false);
    }

    private void ShowProxiesSection()
    {
        HomeSection.Visibility = Visibility.Collapsed;
        RulesSection.Visibility = Visibility.Collapsed;
        ProxiesSection.Visibility = Visibility.Visible;
        LogsSection.Visibility = Visibility.Collapsed;
        SectionTitleTextBlock.Text = "代理管理";
        SectionDescriptionTextBlock.Text = "维护 HTTP、HTTPS、SOCKS5 代理节点，供规则模块选择。";
        ApplyNavState(HomeNavButton, false);
        ApplyNavState(RulesNavButton, false);
        ApplyNavState(ProxiesNavButton, true);
        ApplyNavState(LogsNavButton, false);
    }


    private void ShowLogsSection()
    {
        HomeSection.Visibility = Visibility.Collapsed;
        RulesSection.Visibility = Visibility.Collapsed;
        ProxiesSection.Visibility = Visibility.Collapsed;
        LogsSection.Visibility = Visibility.Visible;
        SectionTitleTextBlock.Text = "日志";
        SectionDescriptionTextBlock.Text = "查看关键运行事件、WinDivert 命中、规则和代理变更。";
        ApplyNavState(HomeNavButton, false);
        ApplyNavState(RulesNavButton, false);
        ApplyNavState(ProxiesNavButton, false);
        ApplyNavState(LogsNavButton, true);
    }
    private static void ApplyNavState(Button button, bool active)
    {
        button.Background = active
            ? new SolidColorBrush(Color.FromRgb(29, 78, 216))
            : new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        button.BorderBrush = active
            ? new SolidColorBrush(Color.FromRgb(96, 165, 250))
            : Brushes.Transparent;
        button.Foreground = Brushes.White;
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }


    private void RecordMatchedPacketRoute(uint processId, long packetDelta, long byteDelta)
    {
        if (processId == 0 || packetDelta <= 0 || !_monitoredProcessBindings.TryGetValue(processId, out var binding))
        {
            return;
        }

        var stat = RuntimeRouteStats.FirstOrDefault(item =>
            item.ProcessId == processId &&
            string.Equals(item.RuleName, binding.RuleName, StringComparison.Ordinal) &&
            string.Equals(item.ProxyName, binding.ProxyName, StringComparison.Ordinal));

        if (stat is null)
        {
            stat = new RuntimeRouteStat
            {
                ProcessId = processId,
                ProcessName = binding.ProcessName,
                RuleName = binding.RuleName,
                ProxyName = binding.ProxyName,
                ProxyAddress = binding.ProxyAddress,
                PacketCount = 0,
                ByteCount = 0,
                LastHitAt = DateTimeOffset.Now
            };

            RuntimeRouteStats.Insert(0, stat);
        }

        stat.ProcessName = binding.ProcessName;
        stat.ProxyName = binding.ProxyName;
        stat.ProxyAddress = binding.ProxyAddress;
        stat.PacketCount += packetDelta;
        stat.ByteCount += byteDelta;
        stat.LastHitAt = DateTimeOffset.Now;

        var ordered = RuntimeRouteStats
            .OrderByDescending(item => item.PacketCount)
            .ThenByDescending(item => item.LastHitAt)
            .ToList();

        RuntimeRouteStats.Clear();
        foreach (var item in ordered.Take(20))
        {
            RuntimeRouteStats.Add(item);
        }

        RuntimeRouteStatsDataGrid.Items.Refresh();
    }
    private void AddLog(string level, string source, string title, string message)
    {
        Logs.Insert(0, new LogEntry
        {
            Level = level,
            Source = source,
            Title = title,
            Message = message
        });

        while (Logs.Count > 500)
        {
            Logs.RemoveAt(Logs.Count - 1);
        }
    }

    private void ExportLogsButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "文本日志 (*.log)|*.log|所有文件 (*.*)|*.*",
            Title = "导出运行日志",
            FileName = $"wfp-runtime-{DateTime.Now:yyyyMMdd-HHmmss}.log"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var lines = Logs.Reverse().Select(log => $"[{log.Timestamp:yyyy-MM-dd HH:mm:ss}] [{log.Level}] [{log.Source}] {log.Title} | {log.Message}").ToArray();
        File.WriteAllLines(dialog.FileName, lines);
        AddLog("Info", "Log", "日志已导出", dialog.FileName);
    }

    private void ClearLogsButton_OnClick(object sender, RoutedEventArgs e)
    {
        Logs.Clear();
        AddLog("Info", "Log", "日志已清空", "已清空当前内存中的运行日志。");
    }

    private void ImportConfigButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "JSON 配置文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            Title = "导入客户端配置"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var snapshot = _appStateStore.LoadFromFile(dialog.FileName);
            if (snapshot is null)
            {
                UpdateStatus("导入失败", "未能从所选文件读取有效配置。", true);
                return;
            }

            ApplySnapshot(snapshot);
            if (_isRuntimeEnabled)
            {
                _winDivertRuntimeService.Start();
            }
            else
            {
                _winDivertRuntimeService.Stop();
            }

            PersistState();
            UpdateHomeStatus();
            UpdateStatus("配置已导入", $"已从 {System.IO.Path.GetFileName(dialog.FileName)} 导入规则和代理配置。", false);
        }
        catch (Exception ex)
        {
            UpdateStatus("导入失败", ex.Message, true);
        }
    }

    private void ExportConfigButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "JSON 配置文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            Title = "导出客户端配置",
            FileName = $"wfp-config-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            _appStateStore.SaveToFile(dialog.FileName, _isRuntimeEnabled, Proxies, Rules);
            UpdateStatus("配置已导出", $"当前配置已导出到 {System.IO.Path.GetFileName(dialog.FileName)}。", false);
        }
        catch (Exception ex)
        {
            UpdateStatus("导出失败", ex.Message, true);
        }
    }

    private void StartServiceButton_OnClick(object sender, RoutedEventArgs e)
    {
        SyncMonitoredProcessIds();
        _lastLoggedFlowEventCount = 0;
        _lastLoggedMatchedFlowCount = 0;
        _lastLoggedMatchedPacketCount = 0;
        _lastLoggedMatchedByteCount = 0;
        _lastLoggedUnmatchedPacketCount = 0;

        if (!_winDivertRuntimeService.Start())
        {
            _isRuntimeEnabled = false;
            UpdateHomeStatus();
            UpdateStatus("服务启动失败", _winDivertRuntimeService.GetStatus().LastError, true);
            return;
        }

        _isRuntimeEnabled = true;
        UpdateHomeStatus();
        PersistState();
        UpdateStatus("服务已开启", "WinDivert 运行时骨架已启动，主页状态已切换到运行中。", false);
    }

    private void StopServiceButton_OnClick(object sender, RoutedEventArgs e)
    {
        _winDivertRuntimeService.Stop();
        RuntimeRouteStats.Clear();
        _lastMonitoredProcessSignature = string.Empty;
        _isRuntimeEnabled = false;
        UpdateHomeStatus();
        PersistState();
        UpdateStatus("服务已关闭", "WinDivert 运行时骨架和主页运行状态已关闭。", false);
    }

    private void RuleTypeComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RulesDataGrid.ItemsSource = _rulesView;
        ProxiesDataGrid.ItemsSource = _proxiesView;
        ApplyRuleFiltersAndSorting();
        ApplyProxyFiltersAndSorting();

        UpdateRuleEditorForType();
    }

    private void OpenAddRuleDialogButton_OnClick(object sender, RoutedEventArgs e)
    {
        _editingRule = null;
        ResetRuleDialogFields();
        RuleDialogTitleTextBlock.Text = "添加规则";
        RuleDialogHintTextBlock.Text = "支持进程名、PID 和窗口拾取三种规则模式。";
        SaveRuleButton.Content = "保存规则";
        AddRuleDialogHost.IsOpen = true;
    }

    private void CloseAddRuleDialogButton_OnClick(object sender, RoutedEventArgs e)
    {
        AddRuleDialogHost.IsOpen = false;
    }

    private void AddRuleButton_OnClick(object sender, RoutedEventArgs e)
    {
        var proxy = RuleProxyComboBox.SelectedItem as ProxyEndpoint;
        if (proxy is null)
        {
            UpdateStatus("无法创建规则", "请先在代理管理模块中至少创建一个代理节点。", true);
            return;
        }

        var matchType = RuleTypeComboBox.SelectedItem as string ?? "ProcessName";
        var matchValue = RuleValueTextBox.Text.Trim();
        var ruleName = RuleNameTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(ruleName) || string.IsNullOrWhiteSpace(matchValue))
        {
            UpdateStatus("无法创建规则", "规则名称和匹配值不能为空。", true);
            return;
        }

        if (matchType == "ProcessId" && !uint.TryParse(matchValue, out _))
        {
            UpdateStatus("无法创建规则", "进程 PID 规则要求匹配值为整数。", true);
            return;
        }

        if (_editingRule is not null)
        {
            _editingRule.RuleName = ruleName;
            _editingRule.MatchType = matchType;
            _editingRule.MatchValue = matchValue;
            _editingRule.ProxyName = proxy.Name;
            _editingRule.ProxyAddress = proxy.DisplayAddress;

            if (_pendingWindowSelection is not null && matchType == "WindowSeedPid" && matchValue == _pendingWindowSelection.SeedPid.ToString())
            {
                AddOrUpdateGroup(_pendingWindowSelection, proxy.DisplayAddress);
            }

            RefreshRuleView();
            RulesDataGrid.SelectedItem = _editingRule;
            AddRuleDialogHost.IsOpen = false;
            PersistState();
            UpdateHomeStatus();
            UpdateStatus("规则已更新", $"{ruleName} 已更新。", false);
            _editingRule = null;
            _pendingWindowSelection = null;
            return;
        }

        Rules.Add(new RuleEntry
        {
            RuleName = ruleName,
            MatchType = matchType,
            MatchValue = matchValue,
            ProxyName = proxy.Name,
            ProxyAddress = proxy.DisplayAddress,
            Enabled = true,
            CreatedAt = DateTimeOffset.Now
        });

        if (_pendingWindowSelection is not null && matchType == "WindowSeedPid" && matchValue == _pendingWindowSelection.SeedPid.ToString())
        {
            AddOrUpdateGroup(_pendingWindowSelection, proxy.DisplayAddress);
        }

        RulesDataGrid.SelectedItem = Rules[^1];
        AddRuleDialogHost.IsOpen = false;
        PersistState();
        UpdateHomeStatus();
        UpdateStatus("规则已创建", $"{ruleName} 已绑定到 {proxy.Name}。", false);
        _pendingWindowSelection = null;
    }

    private void AddProxyButton_OnClick(object sender, RoutedEventArgs e)
    {
        var name = ProxyNameTextBox.Text.Trim();
        var host = ProxyHostTextBox.Text.Trim();
        var type = ProxyTypeComboBox.SelectedItem as string ?? "SOCKS5";
        var username = ProxyUsernameTextBox.Text.Trim();
        var password = ProxyPasswordBox.Password;

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(host))
        {
            UpdateStatus("无法创建代理", "代理名称和主机地址不能为空。", true);
            return;
        }

        if (!int.TryParse(ProxyPortTextBox.Text.Trim(), out var port) || port <= 0)
        {
            UpdateStatus("无法创建代理", "代理端口必须是正整数。", true);
            return;
        }

        if (_editingProxy is not null)
        {
            var oldName = _editingProxy.Name;
            var oldAddress = _editingProxy.DisplayAddress;

            _editingProxy.Name = name;
            _editingProxy.Type = type;
            _editingProxy.Host = host;
            _editingProxy.Port = port;
            _editingProxy.Username = username;
            _editingProxy.Password = password;

            _ruleProxyCoordinator.SyncRulesAfterProxyEdit(Rules, _editingProxy, oldName, oldAddress);

            RefreshProxyBindings();
            RefreshProxyView();
            ProxiesDataGrid.SelectedItem = _editingProxy;
            AddProxyDialogHost.IsOpen = false;
            PersistState();
            UpdateHomeStatus();
            UpdateStatus("代理已更新", $"已更新 {_editingProxy.DisplayAddress}。", false);
            _editingProxy = null;
            return;
        }

        var proxy = new ProxyEndpoint
        {
            Name = name,
            Type = type,
            Host = host,
            Port = port,
            Username = username,
            Password = password,
            Enabled = true
        };

        Proxies.Add(proxy);
        RefreshProxyBindings();
        RuleProxyComboBox.SelectedItem = proxy;
        ProxiesDataGrid.SelectedItem = proxy;
        AddProxyDialogHost.IsOpen = false;
        PersistState();
        UpdateHomeStatus();
        UpdateStatus("代理已创建", $"已新增 {proxy.DisplayAddress}。", false);
    }

    private void RemoveProxyButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (ProxiesDataGrid.SelectedItem is not ProxyEndpoint proxy)
        {
            UpdateStatus("未选择代理", "请先选择一个代理节点再删除。", true);
            return;
        }

        _ruleProxyCoordinator.DisableRulesForDeletedProxy(Rules, proxy);

        Proxies.Remove(proxy);
        RefreshProxyBindings();
        RefreshProxyView();
        PersistState();
        UpdateHomeStatus();
        UpdateStatus("代理已移除", $"已删除 {proxy.Name}，引用它的规则已被停用。", false);
    }

    private void ToggleProxyEnabledButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProxyEndpoint proxy })
        {
            return;
        }

        proxy.Enabled = !proxy.Enabled;

        _ruleProxyCoordinator.SyncRulesAfterProxyToggle(Rules, proxy);

        ProxiesDataGrid.SelectedItem = proxy;
        PersistState();
        UpdateHomeStatus();
        UpdateStatus(
            proxy.Enabled ? "代理已启用" : "代理已禁用",
            proxy.Enabled
                ? $"{proxy.Name} 已启用，关联规则已恢复启用。"
                : $"{proxy.Name} 已禁用，关联规则已同步停用。",
            false);
    }

    private void DeleteProxyButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProxyEndpoint proxy })
        {
            return;
        }

        ProxiesDataGrid.SelectedItem = proxy;
        RemoveProxyButton_OnClick(sender, e);
    }

    private void EditProxyButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProxyEndpoint proxy })
        {
            return;
        }

        _editingProxy = proxy;
        ProxyNameTextBox.Text = proxy.Name;
        ProxyTypeComboBox.SelectedItem = proxy.Type;
        ProxyHostTextBox.Text = proxy.Host;
        ProxyPortTextBox.Text = proxy.Port.ToString();
        ProxyUsernameTextBox.Text = proxy.Username;
        ProxyPasswordBox.Password = proxy.Password;
        ProxyDialogTitleTextBlock.Text = "编辑代理节点";
        ProxyDialogHintTextBlock.Text = "修改后会立即更新列表，并同步刷新引用该代理的规则地址。";
        SaveProxyButton.Content = "保存修改";
        AddProxyDialogHost.IsOpen = true;
    }

    private void RulesDataGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RulesDataGrid.SelectedItem is not RuleEntry rule)
        {
            return;
        }

        UpdateStatus("规则已选中", $"当前规则: {rule.RuleName}，匹配 {rule.MatchType} = {rule.MatchValue}。", false);
    }

    private void DeleteRuleButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RuleEntry rule })
        {
            return;
        }

        var removedGroup = _ruleProxyCoordinator.RemoveWindowGroupForRule(ProxyGroups, rule);
        if (removedGroup is not null)
        {
            HideHighlight(removedGroup);
        }

        Rules.Remove(rule);
        PersistState();
        UpdateHomeStatus();
        UpdateStatus("规则已删除", $"{rule.RuleName} 已删除。", false);
    }

    private void EditRuleButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RuleEntry rule })
        {
            return;
        }

        _editingRule = rule;
        RuleNameTextBox.Text = rule.RuleName;
        RuleTypeComboBox.SelectedItem = rule.MatchType;
        RuleValueTextBox.Text = rule.MatchValue;
        RuleProxyComboBox.SelectedItem = Proxies.FirstOrDefault(proxy => proxy.Name == rule.ProxyName);
        RuleDialogTitleTextBlock.Text = "编辑规则";
        RuleDialogHintTextBlock.Text = "修改规则后会立即更新列表；窗口拾取规则也可以在这里重新拾取。";
        SaveRuleButton.Content = "保存修改";
        AddRuleDialogHost.IsOpen = true;
    }

    private void ToggleRuleEnabledButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RuleEntry rule })
        {
            return;
        }

        rule.Enabled = !rule.Enabled;
        RefreshRuleView();
        RulesDataGrid.SelectedItem = rule;
        PersistState();
        UpdateHomeStatus();
        UpdateStatus(rule.Enabled ? "规则已启用" : "规则已禁用", $"{rule.RuleName} 已{(rule.Enabled ? "启用" : "禁用")}。", false);
    }

    private void PickerButton_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isPicking = true;
        Mouse.Capture(PickerButton);
        Mouse.OverrideCursor = Cursors.Cross;
        CurrentPointTextBlock.Text = "拾取模式已开启，拖到目标窗口后松开鼠标。";
        UpdateStatus("拾取模式已开启", "窗口拾取结果将生成 WindowSeedPid 规则。", false);
    }

    private void PickerButton_OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPicking)
        {
            return;
        }

        var point = _windowPickerService.GetCursorPosition();
        CurrentPointTextBlock.Text = $"当前拾取坐标: {point.X:0}, {point.Y:0}";
    }

    private void PickerButton_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPicking)
        {
            return;
        }

        _isPicking = false;
        Mouse.Capture(null);
        Mouse.OverrideCursor = null;

        var proxy = RuleProxyComboBox.SelectedItem as ProxyEndpoint;
        if (proxy is null)
        {
            UpdateStatus("窗口绑定失败", "请先选择一个代理节点。", true);
            return;
        }

        try
        {
            var selection = _windowPickerService.PickWindowAtCursor();
            _pendingWindowSelection = selection;
            RuleTypeComboBox.SelectedItem = "WindowSeedPid";
            RuleValueTextBox.Text = selection.SeedPid.ToString();

            if (string.IsNullOrWhiteSpace(RuleNameTextBox.Text) ||
                RuleNameTextBox.Text == "浏览器分流规则" ||
                RuleNameTextBox.Text.StartsWith("窗口规则 -", StringComparison.Ordinal))
            {
                RuleNameTextBox.Text = $"窗口规则 - {selection.ProcessName}";
            }

            AddOrUpdateGroup(selection, proxy.DisplayAddress);
            CurrentPointTextBlock.Text = $"已拾取窗口: {selection.WindowTitle} ({selection.SeedPid})";
            UpdateHomeStatus();
            UpdateStatus("窗口已拾取", $"已捕获 {selection.WindowTitle}，保存规则后生效。", false);
        }
        catch (Exception ex)
        {
            UpdateStatus("窗口绑定失败", ex.Message, true);
        }
    }

    private void AddWindowRule(WindowSelection selection, ProxyEndpoint proxy)
    {
        Rules.Add(new RuleEntry
        {
            RuleName = string.IsNullOrWhiteSpace(RuleNameTextBox.Text) ? $"窗口规则 - {selection.ProcessName}" : RuleNameTextBox.Text.Trim(),
            MatchType = "WindowSeedPid",
            MatchValue = selection.SeedPid.ToString(),
            ProxyName = proxy.Name,
            ProxyAddress = proxy.DisplayAddress,
            Enabled = true,
            CreatedAt = DateTimeOffset.Now
        });

        AddOrUpdateGroup(selection, proxy.DisplayAddress);
        RulesDataGrid.SelectedItem = Rules[^1];
        UpdateHomeStatus();
    }

    private void HighlightSelectedButton_OnClick(object sender, RoutedEventArgs e)
    {
        var group = ProxyGroups.LastOrDefault();
        if (group is null)
        {
            UpdateStatus("没有可高亮的窗口组", "当前没有通过窗口拾取创建的窗口规则。", true);
            return;
        }

        ToggleHighlight(group);
    }

    private void RemoveSelectedButton_OnClick(object sender, RoutedEventArgs e)
    {
        var group = ProxyGroups.LastOrDefault();
        if (group is null)
        {
            UpdateStatus("没有可移除的窗口组", "当前没有通过窗口拾取创建的窗口规则。", true);
            return;
        }

        HideHighlight(group);
        ProxyGroups.Remove(group);
        UpdateHomeStatus();

        var relatedRules = Rules.Where(rule => rule.MatchType == "WindowSeedPid" && rule.MatchValue == group.SeedPid.ToString()).ToList();
        foreach (var rule in relatedRules)
        {
            rule.Enabled = false;
        }

        PersistState();
        UpdateHomeStatus();
        UpdateStatus("窗口组已移除", $"Seed PID = {group.SeedPid} 的窗口组已删除，对应窗口规则已停用。", false);
    }

    private void GroupsDataGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 活跃窗口组已从页面移除，保留方法仅避免事件签名变更。
    }

    private void RefreshTimer_OnTick(object? sender, EventArgs e)
    {
        foreach (var group in ProxyGroups.ToArray())
        {
            RefreshGroup(group);
        }
        SyncMonitoredProcessIds();
        UpdateHomeStatus();

    }

    private void AddOrUpdateGroup(WindowSelection selection, string proxyAddress)
    {
        var existing = ProxyGroups.FirstOrDefault(group => group.Hwnd == selection.Hwnd || group.SeedPid == selection.SeedPid);
        if (existing is null)
        {
            existing = new WindowProxyGroup
            {
                Hwnd = selection.Hwnd,
                SeedPid = selection.SeedPid,
                WindowTitle = selection.WindowTitle,
                ProcessName = selection.ProcessName,
                ProxyAddress = proxyAddress
            };
            ProxyGroups.Add(existing);
        }
        else
        {
            existing.WindowTitle = selection.WindowTitle;
            existing.ProcessName = selection.ProcessName;
            existing.ProxyAddress = proxyAddress;
        }

        RefreshGroup(existing);
        UpdateHomeStatus();
    }

    private void RefreshGroup(WindowProxyGroup group)
    {
        try
        {
            var tracked = _processTreeMonitor.GetTrackedProcessIds(group.SeedPid);
            group.UpdateTrackedPids(tracked);
            group.ProcessName = ProcessTreeMonitor.TryGetProcessName(group.SeedPid) ?? group.ProcessName;

            if (group.HighlightEnabled && _windowPickerService.TryGetBounds(group.Hwnd) is { } bounds)
            {
                ShowHighlight(group, bounds);
            }
        }
        catch (Exception ex)
        {
            UpdateStatus("进程树刷新失败", ex.Message, true);
        }
    }

    private void ToggleHighlight(WindowProxyGroup group)
    {
        if (group.HighlightEnabled)
        {
            HideHighlight(group);
            UpdateStatus("高亮已关闭", $"已关闭 {group.WindowTitle} 的高亮边框。", false);
            return;
        }

        if (_windowPickerService.TryGetBounds(group.Hwnd) is not { } bounds)
        {
            UpdateStatus("高亮失败", "无法读取当前窗口边界。", true);
            return;
        }

        ShowHighlight(group, bounds);
        group.HighlightEnabled = true;
        UpdateStatus("高亮已开启", $"已为 {group.WindowTitle} 绘制高亮边框。", false);
    }

    private void ShowHighlight(WindowProxyGroup group, Rect bounds)
    {
        if (!_highlightWindows.TryGetValue(group.Id, out var overlay))
        {
            overlay = new HighlightOverlayWindow();
            _highlightWindows[group.Id] = overlay;
        }

        overlay.UpdateBounds(bounds);
        if (!overlay.IsVisible)
        {
            overlay.Show();
        }

        group.HighlightEnabled = true;
    }

    private void HideHighlight(WindowProxyGroup group)
    {
        if (_highlightWindows.Remove(group.Id, out var overlay))
        {
            overlay.Close();
        }

        group.HighlightEnabled = false;
    }

    private void UpdateRuleEditorForType()
    {
        var selectedType = RuleTypeComboBox.SelectedItem as string ?? "ProcessName";
        switch (selectedType)
        {
            case "ProcessName":
                HintAssist.SetHint(RuleValueTextBox, "进程名");
                if (string.IsNullOrWhiteSpace(RuleValueTextBox.Text) || RuleValueTextBox.Text.All(char.IsDigit) || RuleValueTextBox.Text.Contains("通过窗口拾取"))
                {
                    RuleValueTextBox.Text = "chrome.exe";
                }
                break;
            case "ProcessId":
                HintAssist.SetHint(RuleValueTextBox, "进程 PID");
                RuleValueTextBox.Text = "1234";
                break;
            case "WindowSeedPid":
                HintAssist.SetHint(RuleValueTextBox, "窗口 Seed PID");
                RuleValueTextBox.Text = "通过窗口拾取生成";
                break;
        }
    }

    private void UpdateStatus(string title, string message, bool isError = false)
    {
        StatusTextBlock.Text = title;
        StatusTextBlock.Foreground = isError ? Brushes.OrangeRed : Brushes.White;
        StatusHintTextBlock.Text = message;
        AddLog(isError ? "Error" : "Info", "App", title, message);
    }

    private void UpdateHomeStatus()
    {
        var runtimeStatus = _winDivertRuntimeService.GetStatus();
        var diagnostics = _homeDiagnosticsService.Build(_isRuntimeEnabled, Rules, Proxies, ProxyGroups, runtimeStatus);

        DriverStatusTextBlock.Text = diagnostics.DriverStatus;
        DriverHintTextBlock.Text = diagnostics.DriverHint;
        RuntimeStatusTextBlock.Text = diagnostics.RuntimeStatus;
        RuntimeHintTextBlock.Text = diagnostics.RuntimeHint;
        RuleEngineStatusTextBlock.Text = diagnostics.RuleEngineStatus;
        RuleEngineHintTextBlock.Text = diagnostics.RuleEngineHint;
        ProxyServiceStatusTextBlock.Text = diagnostics.ProxyServiceStatus;
        ProxyServiceHintTextBlock.Text = diagnostics.ProxyServiceHint;
        FakeIpStatusTextBlock.Text = diagnostics.FakeIpStatus;
        EnabledRulesCountTextBlock.Text = diagnostics.EnabledRules.ToString();
        TotalRulesCountTextBlock.Text = $"总规则 {diagnostics.TotalRules} 条";
        EnabledProxiesCountTextBlock.Text = diagnostics.EnabledProxies.ToString();
        TotalProxiesCountTextBlock.Text = $"总代理 {diagnostics.TotalProxies} 个";
        WindowGroupCountTextBlock.Text = diagnostics.WindowRuleGroups.ToString();
        LastCheckedTextBlock.Text = diagnostics.CheckedAtDisplay;

        if (runtimeStatus.SocketEventCount > _lastLoggedFlowEventCount)
        {
            var flowDelta = runtimeStatus.SocketEventCount - _lastLoggedFlowEventCount;
            var flowEventName = runtimeStatus.LastSocketEventCode switch
            {
                4 => "CONNECT",
                6 => "ACCEPT",
                7 => "CLOSE",
                _ => $"事件码 {runtimeStatus.LastSocketEventCode}"
            };
            var flowMessage = $"新增 SOCKET 事件 {flowDelta} 次，最近 PID = {runtimeStatus.LastSocketProcessId}，最近事件 = {flowEventName}，当前受控 PID {runtimeStatus.MonitoredProcessCount} 个。";
            if (_monitoredProcessBindings.TryGetValue(runtimeStatus.LastSocketProcessId, out var flowBinding))
            {
                flowMessage = $"收到 SOCKET 事件，PID={flowBinding.ProcessId}，进程={flowBinding.ProcessName}，规则={flowBinding.RuleName}，匹配={flowBinding.MatchType}:{flowBinding.MatchValue}，事件={flowEventName}。";
            }
            else if (runtimeStatus.LastSocketProcessId > 0)
            {
                flowMessage = $"收到 SOCKET 事件，PID={runtimeStatus.LastSocketProcessId}，事件={flowEventName}，但该 PID 不在当前受控集合中。";
            }

            AddLog("Info", "WinDivert", "收到 SOCKET 事件", flowMessage);
            _lastLoggedFlowEventCount = runtimeStatus.SocketEventCount;
        }

        if (runtimeStatus.MatchedSocketEventCount > _lastLoggedMatchedFlowCount)
        {
            var delta = runtimeStatus.MatchedSocketEventCount - _lastLoggedMatchedFlowCount;
            var message = $"新增命中 {delta} 次，最近 PID = {runtimeStatus.LastMatchedProcessId}，当前受控 PID {runtimeStatus.MonitoredProcessCount} 个，跟踪流 {runtimeStatus.TrackedFlowCount} 条。";
            if (_monitoredProcessBindings.TryGetValue(runtimeStatus.LastMatchedProcessId, out var binding))
            {
                message = $"PID={binding.ProcessId}，进程={binding.ProcessName}，规则={binding.RuleName}，匹配={binding.MatchType}:{binding.MatchValue}，代理={binding.ProxyName}。";
            }

            AddLog("Info", "WinDivert", "命中受控进程", message);
            _lastLoggedMatchedFlowCount = runtimeStatus.MatchedSocketEventCount;
        }

        if (runtimeStatus.UnmatchedPacketCount > _lastLoggedUnmatchedPacketCount && runtimeStatus.MatchedPacketCount == 0)
        {
            AddLog("Info", "WinDivert", "流量未匹配调试", $"最近 SOCKET = {runtimeStatus.LastTrackedSocketSummary} | 最近未匹配包 = {runtimeStatus.LastUnmatchedPacketSummary}");
            _lastLoggedUnmatchedPacketCount = runtimeStatus.UnmatchedPacketCount;
        }

        if (runtimeStatus.MatchedPacketCount > _lastLoggedMatchedPacketCount)
        {
            var delta = runtimeStatus.MatchedPacketCount - _lastLoggedMatchedPacketCount;
            var message = $"新增命中流量包 {delta} 个，累计命中字节 {runtimeStatus.MatchedByteCount}，最近 PID = {runtimeStatus.LastPacketProcessId}。";
            if (_monitoredProcessBindings.TryGetValue(runtimeStatus.LastPacketProcessId, out var packetBinding))
            {
                message = $"PID={packetBinding.ProcessId}，进程={packetBinding.ProcessName}，规则={packetBinding.RuleName}，匹配={packetBinding.MatchType}:{packetBinding.MatchValue}，代理={packetBinding.ProxyName}，累计命中流量包 {runtimeStatus.MatchedPacketCount}，累计字节 {runtimeStatus.MatchedByteCount}。";
            }

            var byteDelta = runtimeStatus.MatchedByteCount - _lastLoggedMatchedByteCount;
            AddLog("Info", "WinDivert", "命中受控流量", message);
            RecordMatchedPacketRoute(runtimeStatus.LastPacketProcessId, delta, byteDelta);
            _lastLoggedMatchedPacketCount = runtimeStatus.MatchedPacketCount;
            _lastLoggedMatchedByteCount = runtimeStatus.MatchedByteCount;
        }
        StartServiceButton.IsEnabled = !_isRuntimeEnabled;
        StopServiceButton.IsEnabled = _isRuntimeEnabled;
    }

    private void ResetProxyDialogFields()
    {
        ProxyNameTextBox.Text = "香港节点 A";
        ProxyTypeComboBox.SelectedItem = "SOCKS5";
        ProxyHostTextBox.Text = "127.0.0.1";
        ProxyPortTextBox.Text = "1080";
        ProxyUsernameTextBox.Text = string.Empty;
        ProxyPasswordBox.Password = string.Empty;
    }

    private void ResetRuleDialogFields()
    {
        RuleNameTextBox.Text = "浏览器分流规则";
        RuleTypeComboBox.SelectedItem = "ProcessName";
        RuleProxyComboBox.SelectedItem = Proxies.FirstOrDefault();
        HintAssist.SetHint(RuleValueTextBox, "进程名");
        RuleValueTextBox.Text = "chrome.exe";
        CurrentPointTextBlock.Text = "未开始窗口拾取";
        _pendingWindowSelection = null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        PersistState();
        _refreshTimer.Stop();
        foreach (var overlay in _highlightWindows.Values.ToArray())
        {
            overlay.Close();
        }

        _highlightWindows.Clear();
        base.OnClosing(e);
    }
}


















































