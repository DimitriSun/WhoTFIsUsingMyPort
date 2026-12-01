using System.Collections.ObjectModel;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.Services;
using Whotfisusingmyport.Core.Collectors;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>
/// Fiddler 风格一体化工作台主 ViewModel：
/// 统一持有单一 LiveMonitorService 与 6 个顶部标签页子 ViewModel，
/// 彻底避免多窗口重复采集，并提供深浅主题切换、录制状态联动与结束进程能力。
/// </summary>
public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    public LiveMonitorService Monitor { get; }
    public TopologyWindowViewModel TopologyVm { get; }
    public PortDetectiveViewModel DetectiveVm { get; }
    public ReplayWindowViewModel ReplayVm { get; }
    public StatsWindowViewModel StatsVm { get; }
    public RecordingsWindowViewModel RecordingsVm { get; }
    public ProcessTreeViewModel ProcessTreeVm { get; }

    private List<PortRowViewModel> _allRows = new();
    private PortSnapshot? _lastSnapshot;
    private int _activeTab; // 0=Ports, 1=Topology, 2=Detective, 3=Replay, 4=Stats, 5=Recordings
    private bool _isProcessTreeView;
    private string? _searchText;
    private int _protocolFilter; // 0=All, 1=TCP, 2=UDP
    private bool _onlyListening;
    private bool _onlyExternal;
    private string _status = Localization.Instance.Get("status_ready");
    private string _recordingStatus = Localization.Instance.Get("status_not_recording");
    private int _kpiConnections;
    private int _kpiListeners;
    private int _kpiExternal;
    private int _kpiRate;
    private readonly Action _langHandler;
    private readonly Action<bool> _themeHandler;

    public ObservableCollection<PortRowViewModel> Rows { get; } = new();

    public event Action? RowsUpdating;
    public event Action? RowsUpdated;
    public event Action? RecordingOrStatusChanged;

    public MainWindowViewModel()
    {
        Monitor = new LiveMonitorService();
        TopologyVm = new TopologyWindowViewModel(Monitor);
        DetectiveVm = new PortDetectiveViewModel(Monitor);
        ReplayVm = new ReplayWindowViewModel();
        StatsVm = new StatsWindowViewModel(Monitor);
        RecordingsVm = new RecordingsWindowViewModel();
        ProcessTreeVm = new ProcessTreeViewModel();

        RefreshCommand = new RelayCommand(async () => await Monitor.RefreshAsync());
        ToggleRecordingCommand = new RelayCommand(ToggleRecording);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ToggleLanguageCommand = new RelayCommand(ToggleLanguage);
        ExpandAllTreeCommand = new RelayCommand(() => ProcessTreeVm.ExpandAll());
        CollapseAllTreeCommand = new RelayCommand(() => ProcessTreeVm.CollapseAll());

        Monitor.SnapshotCaptured += OnSnapshotCaptured;
        Monitor.CaptureError += OnCaptureError;
        Monitor.RecordingStateChanged += OnRecordingStateChanged;

        _langHandler = () =>
        {
            OnPropertyChanged(nameof(ThemeButtonText));
            OnPropertyChanged(nameof(RecordingButtonText));
            UpdateRecordingStatus();
        };
        Localization.Instance.LanguageChanged += _langHandler;

        _themeHandler = _ =>
        {
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(ThemeButtonText));
        };
        App.ThemeChanged += _themeHandler;

        _ = Monitor.RefreshAsync();
    }

    // ---------- Top Tabs (Fiddler-style, no sidebar) ----------
    public int ActiveTab
    {
        get => _activeTab;
        set
        {
            if (Set(ref _activeTab, value))
            {
                OnPropertyChanged(nameof(IsPortsTab));
                OnPropertyChanged(nameof(IsTopologyTab));
                OnPropertyChanged(nameof(IsDetectiveTab));
                OnPropertyChanged(nameof(IsReplayTab));
                OnPropertyChanged(nameof(IsStatsTab));
                OnPropertyChanged(nameof(IsRecordingsTab));
                TopologyVm.IsActiveTab = value == 1;
                if (value == 5) RecordingsVm.Refresh();
            }
        }
    }

    public bool IsPortsTab { get => _activeTab == 0; set { if (value) ActiveTab = 0; } }
    public bool IsTopologyTab { get => _activeTab == 1; set { if (value) ActiveTab = 1; } }
    public bool IsDetectiveTab { get => _activeTab == 2; set { if (value) ActiveTab = 2; } }
    public bool IsReplayTab { get => _activeTab == 3; set { if (value) ActiveTab = 3; } }
    public bool IsStatsTab { get => _activeTab == 4; set { if (value) ActiveTab = 4; } }
    public bool IsRecordingsTab { get => _activeTab == 5; set { if (value) ActiveTab = 5; } }

    // ---------- Filters ----------
    public string? SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) ApplyFilter(); }
    }

    public int ProtocolFilter
    {
        get => _protocolFilter;
        set
        {
            if (Set(ref _protocolFilter, value))
            {
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterTcp));
                OnPropertyChanged(nameof(IsFilterUdp));
                ApplyFilter();
            }
        }
    }

    public bool IsFilterAll { get => _protocolFilter == 0; set { if (value) ProtocolFilter = 0; } }
    public bool IsFilterTcp { get => _protocolFilter == 1; set { if (value) ProtocolFilter = 1; } }
    public bool IsFilterUdp { get => _protocolFilter == 2; set { if (value) ProtocolFilter = 2; } }

    public bool OnlyListening
    {
        get => _onlyListening;
        set { if (Set(ref _onlyListening, value)) ApplyFilter(); }
    }

    public bool OnlyExternal
    {
        get => _onlyExternal;
        set { if (Set(ref _onlyExternal, value)) ApplyFilter(); }
    }

    public bool AutoRefresh
    {
        get => Monitor.AutoRefresh;
        set
        {
            if (Monitor.AutoRefresh == value) return;
            Monitor.AutoRefresh = value;
            OnPropertyChanged();
        }
    }

    // ---------- KPIs & Status ----------
    public int KpiConnections { get => _kpiConnections; private set => Set(ref _kpiConnections, value); }
    public int KpiListeners { get => _kpiListeners; private set => Set(ref _kpiListeners, value); }
    public int KpiExternal { get => _kpiExternal; private set => Set(ref _kpiExternal, value); }
    public int KpiRate { get => _kpiRate; private set => Set(ref _kpiRate, value); }

    public string Status { get => _status; set => Set(ref _status, value); }
    public string RecordingStatus { get => _recordingStatus; set => Set(ref _recordingStatus, value); }
    public bool IsRecording => Monitor.IsRecording;
    public string RecordingButtonText => IsRecording ? L10n.StopRecording : L10n.StartRecording;

    public bool IsDarkTheme => App.IsDarkTheme;
    public string ThemeButtonText => IsDarkTheme ? L10n.ThemeDark : L10n.ThemeLight;

    public bool IsFlatListView
    {
        get => !_isProcessTreeView;
        set { if (value) IsProcessTreeView = false; }
    }

    public bool IsProcessTreeView
    {
        get => _isProcessTreeView;
        set
        {
            if (Set(ref _isProcessTreeView, value))
            {
                OnPropertyChanged(nameof(IsFlatListView));
                if (value) RefreshProcessTree();
            }
        }
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand ToggleRecordingCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand ToggleLanguageCommand { get; }
    public RelayCommand ExpandAllTreeCommand { get; }
    public RelayCommand CollapseAllTreeCommand { get; }

    // ---------- Actions ----------
    public void ToggleRecording()
    {
        if (Monitor.IsRecording) Monitor.StopRecording();
        else Monitor.StartRecording();
    }

    public void ToggleTheme() => App.ApplyTheme(!App.IsDarkTheme, persist: true);

    public void ToggleLanguage()
    {
        var next = Localization.Instance.IsEn ? UiLanguage.ZhCn : UiLanguage.En;
        Localization.Instance.Language = next;
        var s = AppSettings.Load();
        s.Language = next == UiLanguage.En ? "en" : "zh";
        s.Save();
    }

    public void OpenDetectiveForPort(int port)
    {
        ActiveTab = 2;
        _ = DetectiveVm.InspectPortAsync(port);
    }

    public void OpenReplayFile(string path)
    {
        ActiveTab = 3;
        _ = ReplayVm.LoadFileAsync(path);
    }

    public string GetListeningPortsSummary(int pid)
    {
        var snap = Monitor.LatestSnapshot;
        if (snap is null) return "-";
        var ports = snap.Listeners
            .Where(l => l.Pid == pid)
            .Select(l => $"{l.Protocol.ToString().ToUpperInvariant()}:{l.Port}")
            .Distinct()
            .Take(12)
            .ToList();
        return ports.Count > 0 ? string.Join(", ", ports) : "-";
    }

    public KillResult ExecuteKillProcess(int pid, string processName, bool entireTree)
    {
        var res = ProcessController.KillProcess(pid, entireTree);
        if (res.Success)
        {
            Status = string.Format(Localization.Instance.Get("kill_success"), processName, pid);
            _ = Monitor.RefreshAsync();
        }
        else
        {
            Status = string.Format(Localization.Instance.Get("kill_failed"), res.ErrorMessage ?? "Unknown");
        }
        return res;
    }

    // ---------- Live Snapshot Handler ----------
    private void OnSnapshotCaptured(PortSnapshot snap, int _)
    {
        var rows = new List<PortRowViewModel>(snap.Connections.Count + snap.Listeners.Count);
        foreach (var c in snap.Connections)
        {
            snap.Processes.TryGetValue(c.Pid, out var p);
            rows.Add(new PortRowViewModel(c, p, Monitor.ServicesForPid(c.Pid)));
        }
        // 补齐主列表的 UDP 监听端点！
        foreach (var l in snap.Listeners)
        {
            if (l.Protocol != Protocol.Udp) continue;
            snap.Processes.TryGetValue(l.Pid, out var p);
            rows.Add(new PortRowViewModel(l, p, Monitor.ServicesForPid(l.Pid)));
        }

        _allRows = rows;
        _lastSnapshot = snap;
        KpiConnections = snap.Connections.Count;
        KpiListeners = snap.Listeners.Count;
        KpiExternal = rows.Count(r => r.IsExternal);
        KpiRate = Monitor.Counter.ConnectsPerMinute;

        ApplyFilter();

        Status = string.Format(L10n.StatusUpdated,
            snap.CapturedAt.ToString("HH:mm:ss"),
            rows.Count,
            snap.Listeners.Count,
            Monitor.Counter.ConnectsPerMinute,
            Monitor.Counter.TotalConnects);
        UpdateRecordingStatus();
    }

    private void OnCaptureError(string message)
    {
        Status = string.Format(L10n.StatusCaptureFailed, message);
    }

    private void OnRecordingStateChanged()
    {
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(RecordingButtonText));
        if (!Monitor.IsRecording && Monitor.Recorder.CurrentFilePath is not null)
        {
            RecordingStatus = string.Format(L10n.StatusStopped,
                Path.GetFileName(Monitor.Recorder.CurrentFilePath),
                Monitor.Recorder.Counter.TotalConnects,
                Monitor.Recorder.Counter.TotalCloses);
            RecordingsVm.Refresh();
        }
        else
        {
            UpdateRecordingStatus();
        }
        RecordingOrStatusChanged?.Invoke();
    }

    private void UpdateRecordingStatus()
    {
        if (!Monitor.IsRecording || Monitor.Recorder.CurrentFilePath is null)
        {
            if (!RecordingStatus.StartsWith(L10n.StatusStopped[..Math.Min(4, L10n.StatusStopped.Length)]))
                RecordingStatus = L10n.StatusNotRecording;
            RecordingOrStatusChanged?.Invoke();
            return;
        }
        var elapsed = DateTime.Now - Monitor.Recorder.StartedAt;
        RecordingStatus = string.Format(L10n.StatusRecording,
            elapsed.ToString(@"mm\:ss"),
            Path.GetFileName(Monitor.Recorder.CurrentFilePath),
            Monitor.Recorder.Counter.TotalConnects,
            Monitor.Recorder.Counter.TotalCloses);
        RecordingOrStatusChanged?.Invoke();
    }

    private void ApplyFilter()
    {
        RowsUpdating?.Invoke();

        var q = _searchText?.Trim();
        IEnumerable<PortRowViewModel> rows = _allRows;

        if (_protocolFilter == 1) rows = rows.Where(r => r.Protocol == "TCP");
        else if (_protocolFilter == 2) rows = rows.Where(r => r.Protocol == "UDP");

        if (_onlyListening) rows = rows.Where(r => r.IsListening);
        if (_onlyExternal) rows = rows.Where(r => r.IsExternal);

        if (!string.IsNullOrEmpty(q))
        {
            rows = rows.Where(r =>
                r.LocalPort.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.PortTag.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Pid.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.ProcessPath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Local.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Remote.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Services.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = rows.ToList();
        UpdateCollection(Rows, filtered);

        if (_isProcessTreeView)
            RefreshProcessTree();

        RowsUpdated?.Invoke();
    }

    private void RefreshProcessTree()
    {
        if (_lastSnapshot is null) return;
        ProcessTreeVm.UpdateFromSnapshot(
            _lastSnapshot,
            Monitor.ServicesForPid,
            _searchText,
            _protocolFilter,
            _onlyListening,
            _onlyExternal);
    }

    /// <summary>增量更新列表，保持未变化行与滚动位置（字典索引加速避免 O(N^2)）。</summary>
    private static void UpdateCollection(ObservableCollection<PortRowViewModel> target, List<PortRowViewModel> source)
    {
        var sourceSet = new HashSet<PortRowViewModel>(source);
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!sourceSet.Contains(target[i]))
                target.RemoveAt(i);
        }

        // 建立现有元素索引，避免内层 O(N^2) 线性扫描
        var indexMap = new Dictionary<PortRowViewModel, int>(target.Count);
        for (int i = 0; i < target.Count; i++)
            indexMap.TryAdd(target[i], i);

        int ti = 0;
        for (int si = 0; si < source.Count; si++)
        {
            var item = source[si];
            if (ti < target.Count && target[ti].Equals(item))
            {
                ti++;
                continue;
            }
            if (indexMap.TryGetValue(item, out int found) && found > ti && found < target.Count && target[found].Equals(item))
            {
                target.Move(found, ti);
                // 仅在移动时刷新局部索引
                for (int k = ti; k <= found; k++) indexMap[target[k]] = k;
                ti++;
            }
            else
            {
                target.Insert(ti, item);
                indexMap.Clear();
                for (int k = 0; k < target.Count; k++) indexMap.TryAdd(target[k], k);
                ti++;
            }
        }
        while (target.Count > source.Count)
            target.RemoveAt(target.Count - 1);
    }

    public void Dispose()
    {
        Monitor.SnapshotCaptured -= OnSnapshotCaptured;
        Monitor.CaptureError -= OnCaptureError;
        Monitor.RecordingStateChanged -= OnRecordingStateChanged;
        Localization.Instance.LanguageChanged -= _langHandler;
        App.ThemeChanged -= _themeHandler;

        TopologyVm.Dispose();
        DetectiveVm.Dispose();
        ReplayVm.Dispose();
        StatsVm.Dispose();
        RecordingsVm.Dispose();
        Monitor.Dispose();
    }
}
