using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Replay;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>一键实时快照拓扑：不录制，直接渲染当前状态。</summary>
public sealed class TopologyWindowViewModel : ObservableObject
{
    private readonly PortCollector _collector = new();
    private TopologyGraph? _graph;
    private string _status = "就绪";
    private AggregateMode _mode = AggregateMode.ProcessPath;
    private bool _showExternal = true;
    private bool _foldSystem = true;
    private bool _capturing;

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

    public IReadOnlyList<string> ModeNames { get; } =
        new[] { "按进程路径", "按进程名", "按端口", "按端口（带进程名）", "按远程网段" };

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
    }

    public async Task CaptureAsync()
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            Status = "采集中…";
            var snap = await Task.Run(() => _collector.Capture());
            var state = new ReplayState { Ts = snap.CapturedAt };
            state.Connections.AddRange(snap.Connections);
            state.Listeners.AddRange(snap.Listeners);
            foreach (var (k, v) in snap.Processes) state.Processes[k] = v;

            Graph = TopologyBuilder.Build(state, Mode, ShowExternal, FoldSystem);
            Status = $"快照 {snap.CapturedAt:HH:mm:ss} · 连接 {snap.Connections.Count} · 监听 {snap.Listeners.Count} · 节点 {Graph.Nodes.Count} · 边 {Graph.Edges.Count}";
        }
        catch (Exception ex)
        {
            Status = $"快照失败: {ex.Message}";
        }
        finally
        {
            _capturing = false;
        }
    }
}
