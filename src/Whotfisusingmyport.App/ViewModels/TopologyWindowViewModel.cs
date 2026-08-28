using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Replay;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>一键实时快照拓扑：不录制，直接渲染当前状态。</summary>
public sealed class TopologyWindowViewModel : ObservableObject
{
    private readonly PortCollector _collector = new();
    private TopologyGraph? _graph;
    private string _status = Localization.Instance.Get("status_ready");
    private AggregateMode _mode = AggregateMode.ProcessPath;
    private bool _showExternal = true;
    private bool _foldSystem = true;
    private bool _capturing;
    private IReadOnlyList<string> _modeNames = BuildModeNames();

    private static IReadOnlyList<string> BuildModeNames() =>
        new[]
        {
            Localization.Instance.Get("mode_proc_path"),
            Localization.Instance.Get("mode_proc_name"),
            Localization.Instance.Get("mode_port"),
            Localization.Instance.Get("mode_port_proc"),
            Localization.Instance.Get("mode_remote_net"),
        };

    private string T(string key) => Localization.Instance.Get(key);

    public TopologyGraph? Graph
    {
        get => _graph;
        private set { _graph = value; OnPropertyChanged(); }
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public AggregateMode Mode
    {
        get => _mode;
        set { if (Set(ref _mode, value)) _ = CaptureAsync(); }
    }

    public bool ShowExternal
    {
        get => _showExternal;
        set { if (Set(ref _showExternal, value)) _ = CaptureAsync(); }
    }

    public bool FoldSystem
    {
        get => _foldSystem;
        set { if (Set(ref _foldSystem, value)) _ = CaptureAsync(); }
    }

    public IReadOnlyList<string> ModeNames
    {
        get => _modeNames;
        private set { _modeNames = value; OnPropertyChanged(); }
    }

    public int ModeIndex
    {
        get => (int)Mode;
        set => Mode = (AggregateMode)value;
    }

    public RelayCommand RefreshCommand { get; }

    public TopologyWindowViewModel()
    {
        RefreshCommand = new RelayCommand(async () => await CaptureAsync());
        _ = CaptureAsync();

        Localization.Instance.LanguageChanged += () =>
        {
            ModeNames = BuildModeNames();
            if (!_capturing && Graph is null) Status = T("status_ready");
        };
    }

    public async Task CaptureAsync()
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            Status = T("topo_capturing");
            var snap = await Task.Run(() => _collector.Capture());
            var state = new ReplayState { Ts = snap.CapturedAt };
            state.Connections.AddRange(snap.Connections);
            state.Listeners.AddRange(snap.Listeners);
            foreach (var (k, v) in snap.Processes) state.Processes[k] = v;

            Graph = TopologyBuilder.Build(state, Mode, ShowExternal, FoldSystem);
            Status = string.Format(T("topo_status"),
                snap.CapturedAt.ToString("HH:mm:ss"),
                snap.Connections.Count,
                snap.Listeners.Count,
                Graph.Nodes.Count,
                Graph.Edges.Count);
        }
        catch (Exception ex)
        {
            Status = string.Format(T("topo_failed"), ex.Message);
        }
        finally
        {
            _capturing = false;
        }
    }
}
