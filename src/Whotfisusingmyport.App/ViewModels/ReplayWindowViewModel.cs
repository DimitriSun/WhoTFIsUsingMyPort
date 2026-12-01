using System.Collections.ObjectModel;
using Avalonia.Threading;
using Whotfisusingmyport.App.Controls;
using Whotfisusingmyport.Core.Recording;
using Whotfisusingmyport.Core.Replay;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>回放页：时间轴 + Skia 拓扑 + 连接表时间切片联动（支持异步加载与 IDisposable 清理）。</summary>
public sealed class ReplayWindowViewModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer _playTimer;
    private ReplayEngine? _engine;
    private double _duration = 60;
    private double _position;
    private bool _isPlaying;
    private int _speed = 1;
    private string _fileInfo = Localization.Instance.Get("replay_no_file");
    private string _timeText = "00:00 / 00:00";
    private string _status = Localization.Instance.Get("replay_open_hint");
    private string _playButtonText = Localization.Instance.Get("replay_play");
    private DateTime _startTime = DateTime.Now;
    private AggregateMode _mode = AggregateMode.PortWithProcess;
    private TopologyLayoutMode _layoutMode = TopologyLayoutMode.Layered;
    private bool _showExternal = true;
    private bool _foldSystem = true;
    private bool _showConnectionsTab;
    private IReadOnlyList<TimelineMarker> _markers = Array.Empty<TimelineMarker>();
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

    public ObservableCollection<PortRowViewModel> Rows { get; } = new();
    public TopologyGraph? Graph { get; private set; }

    public string FileInfo { get => _fileInfo; set => Set(ref _fileInfo, value); }
    public string TimeText { get => _timeText; set => Set(ref _timeText, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string PlayButtonText { get => _playButtonText; set => Set(ref _playButtonText, value); }
    public bool IsPlaying { get => _isPlaying; private set => Set(ref _isPlaying, value); }
    public int Speed { get => _speed; set { if (Set(ref _speed, value)) { OnPropertyChanged(nameof(IsSpeed1)); OnPropertyChanged(nameof(IsSpeed2)); OnPropertyChanged(nameof(IsSpeed4)); } } }
    public bool IsSpeed1 => _speed == 1;
    public bool IsSpeed2 => _speed == 2;
    public bool IsSpeed4 => _speed == 4;
    public double Duration { get => _duration; set => Set(ref _duration, value); }
    public double Position { get => _position; set => Set(ref _position, value); }
    public DateTime StartTime { get => _startTime; set => Set(ref _startTime, value); }

    public bool ShowConnectionsTab
    {
        get => _showConnectionsTab;
        set
        {
            if (Set(ref _showConnectionsTab, value))
                OnPropertyChanged(nameof(ShowTopologyTab));
        }
    }
    public bool ShowTopologyTab => !_showConnectionsTab;

    public IReadOnlyList<TimelineMarker> Markers
    {
        get => _markers;
        private set { _markers = value; OnPropertyChanged(); }
    }

    public AggregateMode Mode
    {
        get => _mode;
        set { if (Set(ref _mode, value)) { OnPropertyChanged(nameof(ModeIndex)); RefreshView(); } }
    }

    public int ModeIndex
    {
        get => (int)Mode;
        set { if (value >= 0 && value <= 4) Mode = (AggregateMode)value; }
    }

    public TopologyLayoutMode LayoutMode
    {
        get => _layoutMode;
        set { if (Set(ref _layoutMode, value)) OnPropertyChanged(nameof(LayoutIndex)); }
    }

    public int LayoutIndex
    {
        get => (int)LayoutMode;
        set { if (value >= 0 && value <= 2) LayoutMode = (TopologyLayoutMode)value; }
    }

    public bool ShowExternal
    {
        get => _showExternal;
        set { if (Set(ref _showExternal, value)) RefreshView(); }
    }

    public bool FoldSystem
    {
        get => _foldSystem;
        set { if (Set(ref _foldSystem, value)) RefreshView(); }
    }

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

    public ReplayWindowViewModel()
    {
        _playTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(250),
            DispatcherPriority.Background,
            (_, _) => PlayTick());

        _langHandler = () =>
        {
            ModeNames = BuildModeNames();
            LayoutNames = BuildLayoutNames();
            PlayButtonText = T(IsPlaying ? "replay_pause" : "replay_play");
            if (_engine is null)
            {
                FileInfo = T("replay_no_file");
                Status = T("replay_open_hint");
            }
            else
            {
                RefreshView();
            }
        };
        Localization.Instance.LanguageChanged += _langHandler;
    }

    public async Task LoadFileAsync(string path)
    {
        try
        {
            _playTimer.Stop();
            IsPlaying = false;
            PlayButtonText = T("replay_play");

            var (file, engine) = await Task.Run(() =>
            {
                var f = RecordingReader.Read(path);
                var eng = new ReplayEngine(f);
                return (f, eng);
            });

            _engine = engine;
            Duration = Math.Max(1, (_engine.EndTime - _engine.StartTime).TotalSeconds);
            StartTime = _engine.StartTime;
            Markers = _engine.Markers.ToList();
            Position = 0;
            FileInfo = string.Format(T("replay_file_info"), Path.GetFileName(path), file.Events.Count, file.Keyframes.Count);
            Status = string.Format(T("replay_loaded"), Path.GetFileName(path));
            RefreshView();
        }
        catch (Exception ex)
        {
            Status = string.Format(T("replay_load_failed"), ex.Message);
        }
    }

    public void LoadFile(string path) => _ = LoadFileAsync(path);

    public void TogglePlay()
    {
        if (_engine is null) return;
        if (IsPlaying)
        {
            _playTimer.Stop();
            IsPlaying = false;
            PlayButtonText = T("replay_play");
        }
        else
        {
            if (Position >= Duration) Position = 0;
            _playTimer.Start();
            IsPlaying = true;
            PlayButtonText = T("replay_pause");
        }
    }

    public void SetSpeed(int speed)
    {
        Speed = speed;
        Status = string.Format(T("replay_speed"), speed);
    }

    public void Seek(double seconds)
    {
        Position = Math.Clamp(seconds, 0, Duration);
        RefreshView();
    }

    private void PlayTick()
    {
        if (_engine is null) return;
        Position += 0.25 * Speed;
        if (Position >= Duration)
        {
            Position = Duration;
            _playTimer.Stop();
            IsPlaying = false;
            PlayButtonText = T("replay_play");
        }
        RefreshView();
    }

    public void RefreshView()
    {
        if (_engine is null) return;
        var t = _engine.StartTime.AddSeconds(Position);
        var state = _engine.Reconstruct(t);

        var labels = new TopologyLabels(T("topo_system_label"), T("topo_external_label"));
        Graph = TopologyBuilder.Build(state, Mode, ShowExternal, FoldSystem, labels);
        OnPropertyChanged(nameof(Graph));

        Rows.Clear();
        foreach (var c in state.Connections)
        {
            Rows.Add(new PortRowViewModel(c,
                state.Processes.TryGetValue(c.Pid, out var p) ? p : null,
                Array.Empty<string>()));
        }
        foreach (var l in state.Listeners)
        {
            if (l.Protocol == Core.Model.Protocol.Udp)
            {
                Rows.Add(new PortRowViewModel(l,
                    state.Processes.TryGetValue(l.Pid, out var p) ? p : null,
                    Array.Empty<string>()));
            }
        }

        TimeText = $"{TimeSpan.FromSeconds(Position):mm\\:ss} / {TimeSpan.FromSeconds(Duration):mm\\:ss}";
        Status = string.Format(T("replay_status"),
            t.ToString("HH:mm:ss"),
            state.Connections.Count,
            state.Listeners.Count,
            Graph.Nodes.Count,
            Graph.Edges.Count);
    }

    public void Dispose()
    {
        _playTimer.Stop();
        Localization.Instance.LanguageChanged -= _langHandler;
    }
}
