using System.Collections.ObjectModel;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Export;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Recording;
using Whotfisusingmyport.Core.Replay;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>录制统计聚合维度。</summary>
public enum AggDimension
{
    Process,
    Port,
}

/// <summary>录制统计的聚合行。</summary>
public sealed class RecordingAggregateRow
{
    public required string Primary { get; init; }
    public required string Secondary { get; init; }
    public required int ConnCount { get; init; }
    public required int ListenCount { get; init; }
}

/// <summary>统计页：实时统计（LiveCharts2）+ 录制统计 + 导出。</summary>
public sealed class StatsWindowViewModel : ObservableObject
{
    private readonly PortCollector _collector = new();
    private readonly SnapshotDiff _liveDiff = new();
    private readonly DispatcherTimer _liveTimer;
    private readonly List<double> _connHistory = new();
    private readonly List<double> _rateHistory = new();
    private ReplayEngine? _engine;
    private RecordingFile? _loadedFile;
    private string _liveSummary = "采集启动中…";
    private string _recFileInfo = "未打开录制文件";
    private string _recSummary = "";
    private AggDimension _dimension = AggDimension.Process;

    public StatsWindowViewModel()
    {
        _liveTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, async (_, _) => await RefreshLiveAsync());
        _liveTimer.Start();
        _ = RefreshLiveAsync();
    }

    public PortSnapshot? LatestSnapshot { get; private set; }
    public ReplayEngine? Engine => _engine;
    public RecordingFile? LoadedFile => _loadedFile;

    /// <summary>录制统计聚合表。</summary>
    public ObservableCollection<RecordingAggregateRow> AggregateRows { get; } = new();

    public string LiveSummary { get => _liveSummary; set => Set(ref _liveSummary, value); }
    public string RecFileInfo { get => _recFileInfo; set => Set(ref _recFileInfo, value); }
    public string RecSummary { get => _recSummary; set => Set(ref _recSummary, value); }

    public IReadOnlyList<string> DimensionNames { get; } = new[] { "按进程", "按端口" };

    public int DimensionIndex
    {
        get => (int)_dimension;
        set
        {
            if (SetDim((AggDimension)value))
            {
                if (_engine is not null)
                {
                    var final = _engine.Reconstruct(_engine.EndTime);
                    BuildAggregate(final);
                }
            }
        }
    }

    public string Col1Header => _dimension == AggDimension.Process ? "进程名" : "端口";
    public string Col2Header => _dimension == AggDimension.Process ? "路径" : "进程名";

    private bool SetDim(AggDimension value)
    {
        if (_dimension == value) return false;
        _dimension = value;
        OnPropertyChanged(nameof(Col1Header));
        OnPropertyChanged(nameof(Col2Header));
        return true;
    }

    // ---- 实时图表（每次构建新实例，LiveCharts 对相同引用不触发更新）----
    private List<ISeries> _liveTopProcess = new();
    private List<ISeries> _liveTrendSeries = new();
    private List<Axis> _liveTrendXAxes = new();
    private List<Axis> _liveTrendYAxes = new();
    private List<Axis> _liveTopXAxes = new();

    public List<ISeries> LiveTopProcess => _liveTopProcess;
    public List<ISeries> LiveTrendSeries => _liveTrendSeries;
    public List<Axis> LiveTrendXAxes => _liveTrendXAxes;
    public List<Axis> LiveTrendYAxes => _liveTrendYAxes;
    public List<Axis> LiveTopXAxes => _liveTopXAxes;

    // ---- 录制图表 ----
    private List<ISeries> _recTrendSeries = new();
    private List<ISeries> _recEventRateSeries = new();
    private List<Axis> _recTrendXAxes = new();
    private List<Axis> _recTrendYAxes = new();
    private List<Axis> _recEventXAxes = new();

    public List<ISeries> RecTrendSeries => _recTrendSeries;
    public List<ISeries> RecEventRateSeries => _recEventRateSeries;
    public List<Axis> RecTrendXAxes => _recTrendXAxes;
    public List<Axis> RecTrendYAxes => _recTrendYAxes;
    public List<Axis> RecEventXAxes => _recEventXAxes;

    public async Task RefreshLiveAsync()
    {
        try
        {
            var snap = await Task.Run(() => _collector.Capture());
            LatestSnapshot = snap;

            var diff = _liveDiff.Push(snap);
            _connHistory.Add(snap.Connections.Count);
            if (_connHistory.Count > 60) _connHistory.RemoveAt(0);
            _rateHistory.Add(diff.Events.Count(e => e.Ty == "connect"));
            if (_rateHistory.Count > 60) _rateHistory.RemoveAt(0);

            BuildTopProcess(snap);
            BuildLiveTrend(snap);
            LiveSummary = $"快照 {snap.CapturedAt:HH:mm:ss} · 连接 {snap.Connections.Count} · 监听 {snap.Listeners.Count} · 进程 {snap.Processes.Count} · 新建/2s {(_rateHistory.Count == 0 ? 0 : _rateHistory[^1])}";
        }
        catch (Exception ex)
        {
            LiveSummary = $"采集失败: {ex.Message}";
        }
    }

    public void LoadFile(string path)
    {
        try
        {
            var file = RecordingReader.Read(path);
            _loadedFile = file;
            _engine = new ReplayEngine(file);
            RecFileInfo = $"{Path.GetFileName(path)} · 事件 {file.Events.Count} · 关键帧 {file.Keyframes.Count}";

            var duration = (_engine.EndTime - _engine.StartTime).TotalSeconds;
            const int samples = 120;
            var counts = new List<double>(samples);
            for (int i = 0; i < samples; i++)
            {
                var t = _engine.StartTime.AddSeconds(duration * i / Math.Max(1, samples - 1));
                counts.Add(_engine.Reconstruct(t).Connections.Count);
            }

            _recTrendSeries = new List<ISeries>
            {
                new LineSeries<double>
                {
                    Values = counts,
                    Name = "连接数",
                    Stroke = new SolidColorPaint(SKColors.SteelBlue) { StrokeThickness = 2 },
                    Fill = null,
                    GeometrySize = 0,
                },
            };
            _recTrendXAxes = new List<Axis>
            {
                new Axis
                {
                    Labeler = v => FormatSeconds(v * duration / samples),
                    LabelsPaint = new SolidColorPaint(SKColors.LightGray),
                    SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
                },
            };
            _recTrendYAxes = new List<Axis> { DefaultAxis() };

            // 事件速率：按秒统计 connect
            var perSec = file.Events.Where(e => e.Ty == "connect")
                .GroupBy(e => DateTimeOffset.Parse(e.Ts).ToUnixTimeSeconds())
                .OrderBy(g => g.Key)
                .ToDictionary(g => g.Key, g => (double)g.Count());
            var secs = perSec.Keys.ToList();
            var rateValues = new List<double>();
            if (secs.Count > 0)
            {
                long min = secs.Min(), max = secs.Max();
                for (long s = min; s <= max; s++) rateValues.Add(perSec.GetValueOrDefault(s, 0));
            }
            _recEventRateSeries = new List<ISeries>
            {
                new LineSeries<double>
                {
                    Values = rateValues,
                    Name = "新连接/秒",
                    Stroke = new SolidColorPaint(SKColors.Orange) { StrokeThickness = 2 },
                    Fill = null,
                    GeometrySize = 0,
                },
            };
            _recEventXAxes = new List<Axis>
            {
                new Axis
                {
                    Labeler = v => FormatSeconds(v),
                    LabelsPaint = new SolidColorPaint(SKColors.LightGray),
                    SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
                },
            };

            // 聚合表（最终状态）
            var final = _engine.Reconstruct(_engine.EndTime);
            BuildAggregate(final);

            RecSummary = $"时长 {TimeSpan.FromSeconds(duration):hh\\:mm\\:ss} · 事件 {file.Events.Count} · 关键帧 {file.Keyframes.Count} · 进程 {file.Processes.Count} · 文件 {new FileInfo(path).Length / 1024.0:F0} KB";
            OnPropertyChanged(nameof(RecTrendSeries));
            OnPropertyChanged(nameof(RecEventRateSeries));
            OnPropertyChanged(nameof(RecTrendXAxes));
            OnPropertyChanged(nameof(RecTrendYAxes));
            OnPropertyChanged(nameof(RecEventXAxes));
        }
        catch (Exception ex)
        {
            RecSummary = $"加载失败: {ex.Message}";
        }
    }

    // ---------- 导出 ----------
    public void ExportEventsCsv(string path) { if (_loadedFile is not null) ExportService.WriteEventsCsv(path, _loadedFile); }
    public void ExportJson(string path) { if (_loadedFile is not null) ExportService.WriteRecordingJson(path, _loadedFile); }
    public void ExportLiveCsv(string path)
    {
        if (LatestSnapshot is null) return;
        ExportService.WriteConnectionsCsv(path, LatestSnapshot.Connections, LatestSnapshot.Processes);
    }

    // ---------- 内部 ----------
    private void BuildTopProcess(PortSnapshot snap)
    {
        var top = snap.Connections
            .GroupBy(c => c.Pid)
            .Select(g => new { Pid = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(10)
            .ToList();
        var labels = top.Select(x =>
            snap.Processes.TryGetValue(x.Pid, out var p) ? p.Name : $"PID {x.Pid}").ToList();

        _liveTopProcess = new List<ISeries>
        {
            new ColumnSeries<double>
            {
                Values = top.Select(x => (double)x.Count).ToList(),
                Name = "连接数",
                Fill = new SolidColorPaint(new SKColor(0x5B, 0x8D, 0xEF)),
            },
        };
        _liveTopXAxes = new List<Axis>
        {
            new Axis
            {
                Labels = labels,
                LabelsPaint = new SolidColorPaint(SKColors.LightGray),
                SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
            },
        };
        OnPropertyChanged(nameof(LiveTopProcess));
        OnPropertyChanged(nameof(LiveTopXAxes));
    }

    private void BuildLiveTrend(PortSnapshot snap)
    {
        _liveTrendSeries = new List<ISeries>
        {
            new LineSeries<double>
            {
                Values = _connHistory.ToList(),
                Name = "连接数",
                Stroke = new SolidColorPaint(SKColors.SteelBlue) { StrokeThickness = 2 },
                Fill = null,
                GeometrySize = 0,
            },
        };
        _liveTrendXAxes = new List<Axis>
        {
            new Axis
            {
                Labeler = v => $"-{(_connHistory.Count - v):F0}s",
                LabelsPaint = new SolidColorPaint(SKColors.LightGray),
                SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
            },
        };
        _liveTrendYAxes = new List<Axis> { DefaultAxis() };
        OnPropertyChanged(nameof(LiveTrendSeries));
        OnPropertyChanged(nameof(LiveTrendXAxes));
        OnPropertyChanged(nameof(LiveTrendYAxes));
    }

    /// <summary>构建聚合表（按进程或按端口）。</summary>
    private void BuildAggregate(ReplayState state)
    {
        AggregateRows.Clear();

        if (_dimension == AggDimension.Process)
        {
            var byPid = state.Connections
                .Where(c => c.Pid != 0) // 排除内核残留（TIME_WAIT pid=0）
                .GroupBy(c => c.Pid);
            foreach (var g in byPid.OrderByDescending(g => g.Count() + state.Listeners.Count(l => l.Pid == g.Key)))
            {
                state.Processes.TryGetValue(g.Key, out var p);
                AggregateRows.Add(new RecordingAggregateRow
                {
                    Primary = p?.Name ?? $"PID {g.Key}",
                    Secondary = p?.Path ?? "",
                    ConnCount = g.Count(),
                    ListenCount = state.Listeners.Count(l => l.Pid == g.Key),
                });
            }
        }
        else
        {
            var byPort = state.Connections
                .Where(c => c.Pid != 0)
                .SelectMany(c => new[] { c.LocalPort, c.RemotePort ?? 0 })
                .Where(p => p != 0)
                .Distinct();
            foreach (var port in byPort.OrderByDescending(p =>
                         state.Connections.Count(c => c.LocalPort == p || c.RemotePort == p) +
                         state.Listeners.Count(l => l.Port == p)))
            {
                var owner = state.Listeners.FirstOrDefault(l => l.Port == port);
                string ownerName = "-";
                if (owner is not null && state.Processes.TryGetValue(owner.Pid, out var op))
                    ownerName = op.Name;
                AggregateRows.Add(new RecordingAggregateRow
                {
                    Primary = port.ToString(),
                    Secondary = ownerName,
                    ConnCount = state.Connections.Count(c => c.LocalPort == port || c.RemotePort == port),
                    ListenCount = state.Listeners.Count(l => l.Port == port),
                });
            }
        }

        OnPropertyChanged(nameof(AggregateRows));
    }

    private static Axis DefaultAxis() => new()
    {
        LabelsPaint = new SolidColorPaint(SKColors.LightGray),
        SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
    };

    private static string FormatSeconds(double s)
    {
        if (double.IsNaN(s) || double.IsInfinity(s)) return "";
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }
}
