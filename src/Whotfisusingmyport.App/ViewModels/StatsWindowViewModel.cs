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

/// <summary>录制统计的按进程聚合行。</summary>
public sealed class RecordingAggregateRow
{
    public required string ProcessName { get; init; }
    public required string Path { get; init; }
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

    public StatsWindowViewModel()
    {
        _liveTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, async (_, _) => await RefreshLiveAsync());
        _liveTimer.Start();
        _ = RefreshLiveAsync();
    }

    public PortSnapshot? LatestSnapshot { get; private set; }
    public ReplayEngine? Engine => _engine;
    public RecordingFile? LoadedFile => _loadedFile;

    /// <summary>录制统计聚合表（按进程）。</summary>
    public ObservableCollection<RecordingAggregateRow> AggregateRows { get; } = new();

    public string LiveSummary { get => _liveSummary; set => Set(ref _liveSummary, value); }
    public string RecFileInfo { get => _recFileInfo; set => Set(ref _recFileInfo, value); }
    public string RecSummary { get => _recSummary; set => Set(ref _recSummary, value); }

    // ---- 实时图表 ----
    public List<ISeries> LiveStatePie { get; } = new();
    public List<ISeries> LiveTopProcess { get; } = new();
    public List<ISeries> LiveTrendSeries { get; } = new();
    public List<Axis> LiveTrendXAxes { get; } = new();
    public List<Axis> LiveTrendYAxes { get; } = new();
    public List<Axis> LiveTopXAxes { get; } = new();

    // ---- 录制图表 ----
    public List<ISeries> RecTrendSeries { get; } = new();
    public List<ISeries> RecEventRateSeries { get; } = new();
    public List<ISeries> RecStatePie { get; } = new();
    public List<Axis> RecTrendXAxes { get; } = new();
    public List<Axis> RecTrendYAxes { get; } = new();
    public List<Axis> RecEventXAxes { get; } = new();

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

            BuildStatePie(LiveStatePie, snap.Connections);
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

            RecTrendSeries.Clear();
            RecTrendSeries.Add(new LineSeries<double>
            {
                Values = counts,
                Name = "连接数",
                Stroke = new SolidColorPaint(SKColors.SteelBlue) { StrokeThickness = 2 },
                Fill = null,
                GeometrySize = 0,
            });
            RecTrendXAxes.Clear();
            RecTrendXAxes.Add(new Axis
            {
                Labeler = v => FormatSeconds(v * duration / samples),
                LabelsPaint = new SolidColorPaint(SKColors.LightGray),
                SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
            });
            RecTrendYAxes.Clear();
            RecTrendYAxes.Add(DefaultAxis());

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
            RecEventRateSeries.Clear();
            RecEventRateSeries.Add(new LineSeries<double>
            {
                Values = rateValues,
                Name = "新连接/秒",
                Stroke = new SolidColorPaint(SKColors.Orange) { StrokeThickness = 2 },
                Fill = null,
                GeometrySize = 0,
            });
            RecEventXAxes.Clear();
            RecEventXAxes.Add(new Axis
            {
                Labeler = v => FormatSeconds(v),
                LabelsPaint = new SolidColorPaint(SKColors.LightGray),
                SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
            });

            // 状态分布（末尾状态）
            var final = _engine.Reconstruct(_engine.EndTime);
            BuildStatePie(RecStatePie, final.Connections);
            BuildAggregate(final);

            RecSummary = $"时长 {TimeSpan.FromSeconds(duration):hh\\:mm\\:ss} · 事件 {file.Events.Count} · 关键帧 {file.Keyframes.Count} · 进程 {file.Processes.Count} · 文件 {new FileInfo(path).Length / 1024.0:F0} KB";
            OnPropertyChanged(nameof(RecTrendSeries));
            OnPropertyChanged(nameof(RecEventRateSeries));
            OnPropertyChanged(nameof(RecStatePie));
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
    private void BuildStatePie(List<ISeries> target, IEnumerable<ConnectionInfo> conns)
    {
        target.Clear();
        var palette = new[]
        {
            new SKColor(0x5B, 0x8D, 0xEF), new SKColor(0xEF, 0xA8, 0x4B), new SKColor(0x7E, 0xC8, 0x6F),
            new SKColor(0xEF, 0x6E, 0x6E), new SKColor(0x9B, 0x7E, 0xD8), new SKColor(0x4B, 0xC8, 0xC8),
            new SKColor(0xE0, 0x5B, 0xB0),
        };
        int i = 0;
        foreach (var g in conns.GroupBy(c => c.State).OrderByDescending(g => g.Count()))
        {
            target.Add(new PieSeries<double>
            {
                Values = new[] { (double)g.Count() },
                Name = $"{g.Key} ({g.Count()})",
                Fill = new SolidColorPaint(palette[i % palette.Length]),
                MaxRadialColumnWidth = double.PositiveInfinity,
            });
            i++;
        }
    }

    private void BuildTopProcess(PortSnapshot snap)
    {
        LiveTopProcess.Clear();
        var top = snap.Connections
            .GroupBy(c => c.Pid)
            .Select(g => new { Pid = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(10)
            .ToList();
        var labels = top.Select(x =>
            snap.Processes.TryGetValue(x.Pid, out var p) ? p.Name : $"PID {x.Pid}").ToList();
        LiveTopProcess.Add(new ColumnSeries<double>
        {
            Values = top.Select(x => (double)x.Count).ToList(),
            Name = "连接数",
            Fill = new SolidColorPaint(new SKColor(0x5B, 0x8D, 0xEF)),
        });
        LiveTopXAxes.Clear();
        LiveTopXAxes.Add(new Axis
        {
            Labels = labels,
            LabelsPaint = new SolidColorPaint(SKColors.LightGray),
            SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
        });
        OnPropertyChanged(nameof(LiveTopProcess));
        OnPropertyChanged(nameof(LiveTopXAxes));
    }

    private void BuildLiveTrend(PortSnapshot snap)
    {
        LiveTrendSeries.Clear();
        LiveTrendSeries.Add(new LineSeries<double>
        {
            Values = _connHistory.ToList(),
            Name = "连接数",
            Stroke = new SolidColorPaint(SKColors.SteelBlue) { StrokeThickness = 2 },
            Fill = null,
            GeometrySize = 0,
        });
        LiveTrendXAxes.Clear();
        LiveTrendXAxes.Add(new Axis
        {
            Labeler = v => $"-{(_connHistory.Count - v):F0}s",
            LabelsPaint = new SolidColorPaint(SKColors.LightGray),
            SeparatorsPaint = new SolidColorPaint(new SKColor(60, 60, 60)) { StrokeThickness = 1 },
        });
        LiveTrendYAxes.Clear();
        LiveTrendYAxes.Add(DefaultAxis());
        OnPropertyChanged(nameof(LiveStatePie));
        OnPropertyChanged(nameof(LiveTrendSeries));
        OnPropertyChanged(nameof(LiveTrendXAxes));
        OnPropertyChanged(nameof(LiveTrendYAxes));
    }

    private void BuildTopProcessPieOrNone() { /* 录制 TOP 进程沿用末尾状态饼图即可 */ }

    /// <summary>构建按进程聚合的连接数统计表。</summary>
    private void BuildAggregate(ReplayState state)
    {
        AggregateRows.Clear();
        var byPid = state.Connections
            .Where(c => c.Pid != 0) // 排除内核残留（TIME_WAIT pid=0）
            .GroupBy(c => c.Pid);
        foreach (var g in byPid.OrderByDescending(g => g.Count() + state.Listeners.Count(l => l.Pid == g.Key)))
        {
            state.Processes.TryGetValue(g.Key, out var p);
            AggregateRows.Add(new RecordingAggregateRow
            {
                ProcessName = p?.Name ?? $"PID {g.Key}",
                Path = p?.Path ?? "",
                ConnCount = g.Count(),
                ListenCount = state.Listeners.Count(l => l.Pid == g.Key),
            });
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
