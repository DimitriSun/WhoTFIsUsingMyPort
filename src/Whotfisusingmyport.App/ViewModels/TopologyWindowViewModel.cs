using Whotfisusingmyport.App.Controls;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.Services;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Replay;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>拓扑标签页 ViewModel：共享全局快照流，切换聚合/过滤/布局时直接复用快照零 WMI 开销。</summary>
public sealed class TopologyWindowViewModel : ObservableObject, IDisposable
{
    private readonly LiveMonitorService _monitor;
    private PortSnapshot? _snapshot;
    private TopologyGraph? _graph;
    private string _status = Localization.Instance.Get("status_ready");
    private AggregateMode _mode = AggregateMode.PortWithProcess;
    private TopologyLayoutMode _layoutMode;
    private bool _showExternal = true;
    private bool _foldSystem = true;
    private string _searchQuery = "";
    private TopoNode? _selectedNode;
    private bool _isActiveTab;
    private bool _dirty;
    private IReadOnlyList<string> _modeNames = BuildModeNames();
    private IReadOnlyList<string> _layoutNames = BuildLayoutNames();
    private readonly Action _langHandler;

    private static IReadOnlyList<string> BuildModeNames() =>
        new[]
        {
            Localization.Instance.Get("mode_proc_path"),
            Localization.Instance.Get("mode_proc_name"),
            Localization.Instance.Get("mode_port"),
            Localization.Instance.Get("mode_port_proc"),
            Localization.Instance.Get("mode_remote_net"),
        };

    private static IReadOnlyList<string> BuildLayoutNames() =>
        new[]
        {
            Localization.Instance.Get("topo_layout_layered"),
            Localization.Instance.Get("topo_layout_grouped"),
            Localization.Instance.Get("topo_layout_force"),
        };

    private string T(string key) => Localization.Instance.Get(key);

    public TopologyWindowViewModel(LiveMonitorService monitor)
    {
        _monitor = monitor;
        var settings = AppSettings.Load();
        _layoutMode = settings.DefaultLayout switch
        {
            "grouped" => TopologyLayoutMode.GroupedGrid,
            "force" => TopologyLayoutMode.ForceDirected,
            _ => TopologyLayoutMode.Layered,
        };

        RefreshCommand = new RelayCommand(async () => await RefreshNowAsync());
        ClearSelectionCommand = new RelayCommand(() => SelectedNode = null);

        _monitor.SnapshotCaptured += OnSnapshotCaptured;

        _langHandler = () =>
        {
            ModeNames = BuildModeNames();
            LayoutNames = BuildLayoutNames();
            RebuildGraphFromSnapshot();
            OnPropertyChanged(nameof(SelectedKindText));
            OnPropertyChanged(nameof(SelectedPathDisplay));
        };
        Localization.Instance.LanguageChanged += _langHandler;

        if (_monitor.LatestSnapshot is { } snap)
        {
            _snapshot = snap;
            RebuildGraphFromSnapshot();
        }
    }

    public TopologyGraph? Graph
    {
        get => _graph;
        private set { _graph = value; OnPropertyChanged(); }
    }

    public string Status { get => _status; set => Set(ref _status, value); }

    public AggregateMode Mode
    {
        get => _mode;
        set
        {
            if (Set(ref _mode, value))
            {
                OnPropertyChanged(nameof(ModeIndex));
                RebuildGraphFromSnapshot();
            }
        }
    }

    public int ModeIndex
    {
        get => (int)Mode;
        set
        {
            if (value >= 0 && value <= 4)
                Mode = (AggregateMode)value;
        }
    }

    public TopologyLayoutMode LayoutMode
    {
        get => _layoutMode;
        set
        {
            if (Set(ref _layoutMode, value))
                OnPropertyChanged(nameof(LayoutIndex));
        }
    }

    public int LayoutIndex
    {
        get => (int)LayoutMode;
        set
        {
            if (value >= 0 && value <= 2)
                LayoutMode = (TopologyLayoutMode)value;
        }
    }

    public bool ShowExternal
    {
        get => _showExternal;
        set { if (Set(ref _showExternal, value)) RebuildGraphFromSnapshot(); }
    }

    public bool FoldSystem
    {
        get => _foldSystem;
        set { if (Set(ref _foldSystem, value)) RebuildGraphFromSnapshot(); }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set => Set(ref _searchQuery, value);
    }

    public bool IsActiveTab
    {
        get => _isActiveTab;
        set
        {
            _isActiveTab = value;
            if (value && (_dirty || _graph is null))
            {
                _dirty = false;
                if (_monitor.LatestSnapshot is not null)
                    _snapshot = _monitor.LatestSnapshot;
                RebuildGraphFromSnapshot();
            }
        }
    }

    public TopoNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (Set(ref _selectedNode, value))
            {
                OnPropertyChanged(nameof(HasSelectedNode));
                OnPropertyChanged(nameof(SelectedLabel));
                OnPropertyChanged(nameof(SelectedKindText));
                OnPropertyChanged(nameof(SelectedGroupText));
                OnPropertyChanged(nameof(SelectedWeight));
                OnPropertyChanged(nameof(SelectedPidText));
                OnPropertyChanged(nameof(SelectedPathDisplay));
                OnPropertyChanged(nameof(SelectedCommandLine));
                OnPropertyChanged(nameof(SelectedServices));
                OnPropertyChanged(nameof(CanInspectPort));
                OnPropertyChanged(nameof(CanOpenFolder));
                OnPropertyChanged(nameof(CanKillSelected));
            }
        }
    }

    public bool HasSelectedNode => _selectedNode is not null;
    public string SelectedLabel => _selectedNode?.Label ?? "";
    public string SelectedKindText => _selectedNode?.Kind switch
    {
        "proc" => T("topo_inspector_kind_proc"),
        "port" => T("topo_inspector_kind_port"),
        "ext" => T("topo_inspector_kind_ext"),
        _ => "",
    };
    public string SelectedGroupText => _selectedNode?.GroupLabel ?? "";
    public int SelectedWeight => _selectedNode?.Weight ?? 0;
    public int? SelectedPid => _selectedNode?.Pid;
    public int? SelectedPort => _selectedNode?.Port;
    public string SelectedPidText => _selectedNode?.Pid is { } pid ? $"PID {pid}" : "-";
    public string SelectedPathDisplay => _selectedNode?.ProcessPath ?? LookupProcess()?.Path ?? "";
    public string SelectedCommandLine => LookupProcess()?.CommandLine ?? "";
    public string SelectedServices => _selectedNode?.Pid is { } pid
        ? string.Join(", ", _monitor.ServicesForPid(pid))
        : "";

    public bool CanInspectPort => _selectedNode?.Port is > 0;
    public bool CanOpenFolder => !string.IsNullOrEmpty(SelectedPathDisplay);
    public bool CanKillSelected => _selectedNode?.Pid is > 4;

    public IReadOnlyList<string> ModeNames
    {
        get => _modeNames;
        private set { _modeNames = value; OnPropertyChanged(); }
    }

    public IReadOnlyList<string> LayoutNames
    {
        get => _layoutNames;
        private set { _layoutNames = value; OnPropertyChanged(); }
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }

    private ProcessDetail? LookupProcess()
    {
        if (_selectedNode?.Pid is { } pid && _snapshot is not null &&
            _snapshot.Processes.TryGetValue(pid, out var p))
            return p;
        return null;
    }

    private void OnSnapshotCaptured(PortSnapshot snap, int _)
    {
        _snapshot = snap;
        // 仅当未首次生成图时自动填充；平时不强制每秒重排拓扑以防打断用户探查，用户可点刷新或切 tab 时更新
        if (_graph is null && _isActiveTab)
            RebuildGraphFromSnapshot();
        else
            _dirty = true;
    }

    public async Task RefreshNowAsync()
    {
        Status = T("topo_capturing");
        var snap = await _monitor.RefreshAsync();
        if (snap is not null)
        {
            _snapshot = snap;
            _dirty = false;
            RebuildGraphFromSnapshot();
        }
    }

    public void RebuildGraphFromSnapshot()
    {
        if (_snapshot is null) return;
        try
        {
            var state = new ReplayState { Ts = _snapshot.CapturedAt };
            state.Connections.AddRange(_snapshot.Connections);
            state.Listeners.AddRange(_snapshot.Listeners);
            foreach (var (k, v) in _snapshot.Processes) state.Processes[k] = v;

            var labels = new TopologyLabels(T("topo_system_label"), T("topo_external_label"));
            Graph = TopologyBuilder.Build(state, Mode, ShowExternal, FoldSystem, labels);
            Status = string.Format(T("topo_status"),
                _snapshot.CapturedAt.ToString("HH:mm:ss"),
                _snapshot.Connections.Count,
                _snapshot.Listeners.Count,
                Graph.Nodes.Count,
                Graph.Edges.Count);
        }
        catch (Exception ex)
        {
            Status = string.Format(T("topo_failed"), ex.Message);
        }
    }

    public void Dispose()
    {
        _monitor.SnapshotCaptured -= OnSnapshotCaptured;
        Localization.Instance.LanguageChanged -= _langHandler;
    }
}
