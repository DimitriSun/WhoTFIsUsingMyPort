using System.Collections.ObjectModel;
using Avalonia.Threading;
using Whotfisusingmyport.Core.Replay;
using Whotfisusingmyport.Core.Recording;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>回放页：时间轴 + 拓扑 + 连接表时间切片联动。</summary>
public sealed class ReplayWindowViewModel : ObservableObject
{
    private readonly DispatcherTimer _playTimer;
    private ReplayEngine? _engine;
    private double _duration = 60;
    private double _position;
    private bool _isPlaying;
    private int _speed = 1;
    private string _fileInfo = "未打开录制文件";
    private string _timeText = "00:00 / 00:00";
    private string _status = "打开一个录制文件开始回放";
    private string _playButtonText = "▶ 播放";
    private DateTime _startTime = DateTime.Now;
    private AggregateMode _mode = AggregateMode.ProcessPath;
    private bool _showExternal = true;
    private bool _foldSystem = true;
    private IReadOnlyList<TimelineMarker> _markers = Array.Empty<TimelineMarker>();

    public ObservableCollection<PortRowViewModel> Rows { get; } = new();
    public TopologyGraph? Graph { get; private set; }

    public string FileInfo { get => _fileInfo; set => Set(ref _fileInfo, value); }
    public string TimeText { get => _timeText; set => Set(ref _timeText, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string PlayButtonText { get => _playButtonText; set => Set(ref _playButtonText, value); }
    public bool IsPlaying { get => _isPlaying; private set => Set(ref _isPlaying, value); }
    public int Speed { get => _speed; set => Set(ref _speed, value); }
    public double Duration { get => _duration; set => Set(ref _duration, value); }
    public double Position { get => _position; set => Set(ref _position, value); }
    public DateTime StartTime { get => _startTime; set => Set(ref _startTime, value); }

    public IReadOnlyList<TimelineMarker> Markers
    {
        get => _markers;
        private set { _markers = value; OnPropertyChanged(); }
    }

    public AggregateMode Mode
    {
        get => _mode;
        set { if (Set(ref _mode, value)) RefreshView(); }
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

    public IReadOnlyList<string> ModeNames { get; } =
        new[] { "按进程路径", "按进程名", "按端口", "按端口（带进程名）", "按远程网段" };

    public int ModeIndex
    {
        get => (int)Mode;
        set => Mode = (AggregateMode)value;
    }

    public ReplayWindowViewModel()
    {
        _playTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(250),
            DispatcherPriority.Background,
            (_, _) => PlayTick());
    }

    public void LoadFile(string path)
    {
        try
        {
            var file = RecordingReader.Read(path);
            _engine = new ReplayEngine(file);
            Duration = Math.Max(1, (_engine.EndTime - _engine.StartTime).TotalSeconds);
            StartTime = _engine.StartTime;
            Markers = _engine.Markers.ToList();
            Position = 0;
            FileInfo = $"{Path.GetFileName(path)} · 事件 {file.Events.Count} · 关键帧 {file.Keyframes.Count}";
            _playTimer.Stop();
            IsPlaying = false;
            PlayButtonText = "▶ 播放";
            Status = $"已加载 {Path.GetFileName(path)}";
            RefreshView();
        }
        catch (Exception ex)
        {
            Status = $"加载失败: {ex.Message}";
        }
    }

    public void TogglePlay()
    {
        if (_engine is null) return;
        if (IsPlaying)
        {
            _playTimer.Stop();
            IsPlaying = false;
            PlayButtonText = "▶ 播放";
        }
        else
        {
            if (Position >= Duration) Position = 0;
            _playTimer.Start();
            IsPlaying = true;
            PlayButtonText = "⏸ 暂停";
        }
    }

    public void SetSpeed(int speed)
    {
        Speed = speed;
        Status = $"速度 {speed}x";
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
            PlayButtonText = "▶ 播放";
        }
        RefreshView();
    }

    public void RefreshView()
    {
        if (_engine is null) return;
        var t = _engine.StartTime.AddSeconds(Position);
        var state = _engine.Reconstruct(t);

        Graph = TopologyBuilder.Build(state, Mode, ShowExternal, FoldSystem);
        OnPropertyChanged(nameof(Graph));

        Rows.Clear();
        foreach (var c in state.Connections)
            Rows.Add(new PortRowViewModel(c,
                state.Processes.TryGetValue(c.Pid, out var p) ? p : null,
                Array.Empty<string>()));

        TimeText = $"{TimeSpan.FromSeconds(Position):mm\\:ss} / {TimeSpan.FromSeconds(Duration):mm\\:ss}";
        Status = $"时刻 {t:HH:mm:ss} · 连接 {state.Connections.Count} · 监听 {state.Listeners.Count} · 节点 {Graph.Nodes.Count} · 边 {Graph.Edges.Count}";
    }
}
