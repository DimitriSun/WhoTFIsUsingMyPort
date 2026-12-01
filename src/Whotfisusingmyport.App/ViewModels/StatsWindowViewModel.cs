using System.Collections.ObjectModel;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Whotfisusingmyport.App.Services;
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

/// <summary>
/// 统计页 ViewModel：共享全局 LiveMonitorService 快照流（零重复 WMI 扫描），
/// 提供实时状态分布 Donut + Top 10 进程 + 连接趋势图表，以及异步录制分析与 O(N) 聚合表。
/// 响应语言切换与深浅主题切换，实现 IDisposable 彻底清理事件订阅。
/// </summary>
public sealed class StatsWindowViewModel : ObservableObject, IDisposable
{
    private const int LiveHistoryCapacity = 60;
    private const int RecordingSampleCount = 120;

    private static readonly SKTypeface ChartTypeface =
        SKTypeface.FromFamilyName("Microsoft YaHei UI")
        ?? SKTypeface.FromFamilyName("Segoe UI")
        ?? SKTypeface.Default;

    private readonly LiveMonitorService _monitor;
    private readonly List<double> _rateHistory = new(LiveHistoryCapacity);

    private ReplayEngine? _engine;
    private RecordingFile? _loadedFile;
    private ReplayState? _finalState;
    private IReadOnlyList<double>? _recCounts;
    private IReadOnlyList<double>? _recRateValues;
    private double _recDuration;
    private double _recRateStepSeconds = 1.0;
    private double _recFileSizeKb;
    private string _loadedPath = "";
    private int _loadVersion;

    private bool _isLiveMode = true;
    private string _liveSummary = "";
    private string _recFileInfo = "";
    private string _recSummary = "";
    private AggDimension _dimension = AggDimension.Process;
    private IReadOnlyList<string> _dimensionNames = BuildDimensionNames();
    private bool _disposed;

    // ---- 主题感知画笔 ----
    private SolidColorPaint _legendTextPaint = null!;
    private SolidColorPaint _tooltipTextPaint = null!;
    private SolidColorPaint _tooltipBackgroundPaint = null!;

    // ---- 实时图表持久化数据源（零闪烁原地更新，绝不每秒重建 Series / Axis） ----
    private readonly ObservableValue _stateListenVal = new(0);
    private readonly ObservableValue _stateEstabVal = new(0);
    private readonly ObservableValue _stateTimeWaitVal = new(0);
    private readonly ObservableValue _stateCloseWaitVal = new(0);
    private readonly ObservableValue _stateOtherVal = new(0);

    private readonly PieSeries<ObservableValue> _stateListenSeries;
    private readonly PieSeries<ObservableValue> _stateEstabSeries;
    private readonly PieSeries<ObservableValue> _stateTimeWaitSeries;
    private readonly PieSeries<ObservableValue> _stateCloseWaitSeries;
    private readonly PieSeries<ObservableValue> _stateOtherSeries;

    private readonly ObservableCollection<ObservableValue> _topValues = new();
    private readonly ColumnSeries<ObservableValue> _topSeries;
    private readonly Axis _topXAxis;
    private readonly Axis _topYAxis;

    private readonly ObservableCollection<ObservableValue> _trendValues = new();
    private readonly LineSeries<ObservableValue> _trendSeries;
    private readonly Axis _trendXAxis;
    private readonly Axis _trendYAxis;

    private readonly List<ISeries> _liveStateSeries;
    private readonly List<ISeries> _liveTopProcess;
    private readonly List<Axis> _liveTopXAxes;
    private readonly List<Axis> _liveTopYAxes;
    private readonly List<ISeries> _liveTrendSeries;
    private readonly List<Axis> _liveTrendXAxes;
    private readonly List<Axis> _liveTrendYAxes;

    // ---- 录制图表 ----
    private List<ISeries> _recTrendSeries = new();
    private List<ISeries> _recEventRateSeries = new();
    private List<Axis> _recTrendXAxes = new();
    private List<Axis> _recTrendYAxes = new();
    private List<Axis> _recEventXAxes = new();
    private List<Axis> _recEventYAxes = new();

    private static IReadOnlyList<string> BuildDimensionNames() =>
        new[] { Localization.Instance.Get("stats_dim_proc"), Localization.Instance.Get("stats_dim_port") };

    private string T(string key) => Localization.Instance.Get(key);

    public StatsWindowViewModel(LiveMonitorService monitor)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _liveSummary = T("status_ready");
        _recFileInfo = T("replay_no_file");

        RefreshThemePaints();

        var palette = ChartPalette.Current;

        _stateListenSeries = CreateStatePieSeries("LISTEN", _stateListenVal, palette.Listen);
        _stateEstabSeries = CreateStatePieSeries("ESTABLISHED", _stateEstabVal, palette.Established);
        _stateTimeWaitSeries = CreateStatePieSeries("TIME_WAIT", _stateTimeWaitVal, palette.TimeWait);
        _stateCloseWaitSeries = CreateStatePieSeries("CLOSE_WAIT", _stateCloseWaitVal, palette.CloseWait);
        _stateOtherSeries = CreateStatePieSeries("Other", _stateOtherVal, palette.Other);
        _liveStateSeries = new List<ISeries>
        {
            _stateListenSeries,
            _stateEstabSeries,
            _stateTimeWaitSeries,
            _stateCloseWaitSeries,
            _stateOtherSeries,
        };

        _topSeries = new ColumnSeries<ObservableValue>
        {
            Values = _topValues,
            Name = T("stats_legend_conns"),
            Fill = new SolidColorPaint(palette.PrimarySeries),
            Stroke = null,
        };
        _topXAxis = CreateAxis(labels: new List<string>(), showSeparators: false);
        _topYAxis = CreateYAxis();
        _liveTopProcess = new List<ISeries> { _topSeries };
        _liveTopXAxes = new List<Axis> { _topXAxis };
        _liveTopYAxes = new List<Axis> { _topYAxis };

        _trendSeries = new LineSeries<ObservableValue>
        {
            Values = _trendValues,
            Name = T("stats_legend_conns"),
            Stroke = new SolidColorPaint(palette.PrimarySeries) { StrokeThickness = 2 },
            Fill = new SolidColorPaint(palette.PrimaryAreaFill),
            GeometrySize = 0,
        };
        _trendXAxis = CreateAxis(labeler: v =>
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "";
            int ago = (int)Math.Round(_trendValues.Count - 1 - v);
            return ago <= 0 ? "0s" : $"-{ago}s";
        });
        _trendYAxis = CreateYAxis();
        _liveTrendSeries = new List<ISeries> { _trendSeries };
        _liveTrendXAxes = new List<Axis> { _trendXAxis };
        _liveTrendYAxes = new List<Axis> { _trendYAxis };

        InitializeEmptyRecordingAxes();

        _monitor.SnapshotCaptured += OnSnapshotCaptured;
        Localization.Instance.LanguageChanged += OnLanguageChanged;
        App.ThemeChanged += OnThemeChanged;

        if (_monitor.LatestSnapshot is { } snap)
            ApplySnapshot(snap, _monitor.LastNewConnects);
    }

    public PortSnapshot? LatestSnapshot { get; private set; }
    public ReplayEngine? Engine => _engine;
    public RecordingFile? LoadedFile => _loadedFile;

    public bool HasLiveSnapshot => LatestSnapshot is not null;
    public bool HasLoadedRecording => _loadedFile is not null;
    public bool HasRecSummary => !string.IsNullOrEmpty(_recSummary);

    /// <summary>实时 / 录制模式切换（扁平芯片栏驱动）。</summary>
    public bool IsLiveMode
    {
        get => _isLiveMode;
        set
        {
            if (Set(ref _isLiveMode, value))
                OnPropertyChanged(nameof(IsRecordingMode));
        }
    }

    public bool IsRecordingMode => !_isLiveMode;

    /// <summary>录制统计聚合表。</summary>
    public ObservableCollection<RecordingAggregateRow> AggregateRows { get; } = new();

    public string LiveSummary { get => _liveSummary; set => Set(ref _liveSummary, value); }
    public string RecFileInfo { get => _recFileInfo; set => Set(ref _recFileInfo, value); }
    public string RecSummary
    {
        get => _recSummary;
        set
        {
            if (Set(ref _recSummary, value))
                OnPropertyChanged(nameof(HasRecSummary));
        }
    }

    public IReadOnlyList<string> DimensionNames
    {
        get => _dimensionNames;
        private set { _dimensionNames = value; OnPropertyChanged(); }
    }

    public int DimensionIndex
    {
        get => (int)_dimension;
        set
        {
            if (value < 0 || value > 1) return;
            if (SetDim((AggDimension)value) && _finalState is not null)
                BuildAggregate(_finalState);
        }
    }

    public string Col1Header => _dimension == AggDimension.Process ? T("col_process") : T("col_local_port");
    public string Col2Header => _dimension == AggDimension.Process ? T("col_path") : T("col_process");

    public SolidColorPaint LegendTextPaint => _legendTextPaint;
    public SolidColorPaint TooltipTextPaint => _tooltipTextPaint;
    public SolidColorPaint TooltipBackgroundPaint => _tooltipBackgroundPaint;

    public List<ISeries> LiveStateSeries => _liveStateSeries;
    public List<ISeries> LiveTopProcess => _liveTopProcess;
    public List<Axis> LiveTopXAxes => _liveTopXAxes;
    public List<Axis> LiveTopYAxes => _liveTopYAxes;
    public List<ISeries> LiveTrendSeries => _liveTrendSeries;
    public List<Axis> LiveTrendXAxes => _liveTrendXAxes;
    public List<Axis> LiveTrendYAxes => _liveTrendYAxes;

    public List<ISeries> RecTrendSeries => _recTrendSeries;
    public List<ISeries> RecEventRateSeries => _recEventRateSeries;
    public List<Axis> RecTrendXAxes => _recTrendXAxes;
    public List<Axis> RecTrendYAxes => _recTrendYAxes;
    public List<Axis> RecEventXAxes => _recEventXAxes;
    public List<Axis> RecEventYAxes => _recEventYAxes;

    private bool SetDim(AggDimension value)
    {
        if (_dimension == value) return false;
        _dimension = value;
        OnPropertyChanged(nameof(DimensionIndex));
        OnPropertyChanged(nameof(Col1Header));
        OnPropertyChanged(nameof(Col2Header));
        return true;
    }

    /// <summary>异步加载录制文件，使用 ReplayEngine.SampleConnectionCounts(120) 线性采样，绝不阻塞 UI。</summary>
    public async Task LoadFileAsync(string path)
    {
        if (_disposed || string.IsNullOrWhiteSpace(path)) return;
        int version = ++_loadVersion;
        IsLiveMode = false;

        try
        {
            var loaded = await Task.Run(() =>
            {
                var file = RecordingReader.Read(path);
                var engine = new ReplayEngine(file);
                double duration = (engine.EndTime - engine.StartTime).TotalSeconds;
                var counts = engine.SampleConnectionCounts(RecordingSampleCount);

                // O(E) 统计每秒 connect 速率（超长录制自动分桶，避免大数组分配）
                var perSec = new Dictionary<long, int>();
                long minSec = long.MaxValue;
                long maxSec = long.MinValue;
                foreach (var ev in file.Events)
                {
                    if (ev.Ty != "connect") continue;
                    long sec = DateTimeOffset.Parse(ev.Ts).ToUnixTimeSeconds();
                    perSec[sec] = perSec.TryGetValue(sec, out int c) ? c + 1 : 1;
                    if (sec < minSec) minSec = sec;
                    if (sec > maxSec) maxSec = sec;
                }

                var rateValues = new List<double>();
                double rateStepSec = 1.0;
                if (perSec.Count > 0)
                {
                    long span = maxSec - minSec + 1;
                    if (span <= 3600)
                    {
                        rateValues.Capacity = (int)span;
                        for (long s = minSec; s <= maxSec; s++)
                            rateValues.Add(perSec.TryGetValue(s, out int c) ? c : 0);
                    }
                    else
                    {
                        const int buckets = 360;
                        rateStepSec = span / (double)buckets;
                        var arr = new double[buckets];
                        foreach (var (sec, count) in perSec)
                        {
                            int idx = Math.Clamp((int)((sec - minSec) / rateStepSec), 0, buckets - 1);
                            arr[idx] += count;
                        }
                        rateValues.AddRange(arr);
                    }
                }

                var finalState = engine.Reconstruct(engine.EndTime);
                double fileSizeKb = new FileInfo(path).Length / 1024.0;
                return (file, engine, duration, counts, rateValues, rateStepSec, finalState, fileSizeKb);
            });

            if (_disposed || version != _loadVersion) return;

            _loadedPath = path;
            _loadedFile = loaded.file;
            _engine = loaded.engine;
            _recDuration = loaded.duration;
            _recCounts = loaded.counts;
            _recRateValues = loaded.rateValues;
            _recRateStepSeconds = loaded.rateStepSec;
            _finalState = loaded.finalState;
            _recFileSizeKb = loaded.fileSizeKb;

            OnPropertyChanged(nameof(HasLoadedRecording));
            UpdateRecordingLabels();
            RebuildRecordingCharts();
            BuildAggregate(_finalState);
        }
        catch (Exception ex)
        {
            if (_disposed || version != _loadVersion) return;
            RecSummary = string.Format(T("replay_load_failed"), ex.Message);
        }
    }

    // ---------- 导出 ----------
    public void ExportEventsCsv(string path)
    {
        if (_loadedFile is not null) ExportService.WriteEventsCsv(path, _loadedFile);
    }

    public void ExportJson(string path)
    {
        if (_loadedFile is not null) ExportService.WriteRecordingJson(path, _loadedFile);
    }

    public void ExportLiveCsv(string path)
    {
        if (LatestSnapshot is null) return;
        ExportService.WriteConnectionsCsv(path, LatestSnapshot.Connections, LatestSnapshot.Processes);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _monitor.SnapshotCaptured -= OnSnapshotCaptured;
        Localization.Instance.LanguageChanged -= OnLanguageChanged;
        App.ThemeChanged -= OnThemeChanged;
    }

    // ---------- 回调 ----------
    private void OnSnapshotCaptured(PortSnapshot snap, int newConnects)
    {
        if (_disposed) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ApplySnapshot(snap, newConnects));
            return;
        }
        ApplySnapshot(snap, newConnects);
    }

    private void ApplySnapshot(PortSnapshot snap, int newConnects)
    {
        if (_disposed) return;
        bool firstSnapshot = LatestSnapshot is null;
        LatestSnapshot = snap;
        if (firstSnapshot)
            OnPropertyChanged(nameof(HasLiveSnapshot));

        _rateHistory.Add(newConnects);
        if (_rateHistory.Count > LiveHistoryCapacity) _rateHistory.RemoveAt(0);

        UpdateStateDistribution(snap);
        UpdateTopProcess(snap);
        UpdateLiveTrend(snap.Connections.Count);
        UpdateLiveSummary();
    }

    private void OnLanguageChanged()
    {
        if (_disposed) return;
        DimensionNames = BuildDimensionNames();
        OnPropertyChanged(nameof(DimensionIndex));
        OnPropertyChanged(nameof(Col1Header));
        OnPropertyChanged(nameof(Col2Header));

        _topSeries.Name = T("stats_legend_conns");
        _trendSeries.Name = T("stats_legend_conns");

        if (LatestSnapshot is not null)
        {
            UpdateLiveSummary();
        }
        else
        {
            LiveSummary = T("status_ready");
        }

        if (_loadedFile is null)
        {
            RecFileInfo = T("replay_no_file");
        }
        else
        {
            UpdateRecordingLabels();
            RebuildRecordingCharts();
        }
    }

    private void OnThemeChanged(bool _)
    {
        if (_disposed) return;
        RefreshThemePaints();
        ApplyLiveChartTheme();
        RebuildRecordingCharts();
    }

    // ---------- 主题与图表构建 ----------
    private void RefreshThemePaints()
    {
        var palette = ChartPalette.Current;
        _legendTextPaint = CreateTextPaint(palette.LegendText);
        _tooltipTextPaint = CreateTextPaint(palette.TooltipText);
        _tooltipBackgroundPaint = new SolidColorPaint(palette.TooltipBg);

        OnPropertyChanged(nameof(LegendTextPaint));
        OnPropertyChanged(nameof(TooltipTextPaint));
        OnPropertyChanged(nameof(TooltipBackgroundPaint));
    }

    private void InitializeEmptyRecordingAxes()
    {
        _recTrendXAxes = new List<Axis> { CreateAxis() };
        _recTrendYAxes = new List<Axis> { CreateYAxis() };
        _recEventXAxes = new List<Axis> { CreateAxis() };
        _recEventYAxes = new List<Axis> { CreateYAxis() };
    }

    private static PieSeries<ObservableValue> CreateStatePieSeries(string name, ObservableValue value, SKColor color) =>
        new()
        {
            Values = new ObservableCollection<ObservableValue> { value },
            Name = name,
            Fill = new SolidColorPaint(color),
            Stroke = null,
            InnerRadius = 48,
        };

    private void ApplyLiveChartTheme()
    {
        var palette = ChartPalette.Current;

        _stateListenSeries.Fill = new SolidColorPaint(palette.Listen);
        _stateEstabSeries.Fill = new SolidColorPaint(palette.Established);
        _stateTimeWaitSeries.Fill = new SolidColorPaint(palette.TimeWait);
        _stateCloseWaitSeries.Fill = new SolidColorPaint(palette.CloseWait);
        _stateOtherSeries.Fill = new SolidColorPaint(palette.Other);

        _topSeries.Fill = new SolidColorPaint(palette.PrimarySeries);
        _topXAxis.LabelsPaint = CreateTextPaint(palette.AxisText);
        _topYAxis.LabelsPaint = CreateTextPaint(palette.AxisText);
        _topYAxis.SeparatorsPaint = new SolidColorPaint(palette.Separator) { StrokeThickness = 1 };

        _trendSeries.Stroke = new SolidColorPaint(palette.PrimarySeries) { StrokeThickness = 2 };
        _trendSeries.Fill = new SolidColorPaint(palette.PrimaryAreaFill);
        _trendXAxis.LabelsPaint = CreateTextPaint(palette.AxisText);
        _trendXAxis.SeparatorsPaint = new SolidColorPaint(palette.Separator) { StrokeThickness = 1 };
        _trendYAxis.LabelsPaint = CreateTextPaint(palette.AxisText);
        _trendYAxis.SeparatorsPaint = new SolidColorPaint(palette.Separator) { StrokeThickness = 1 };
    }

    private void UpdateLiveSummary()
    {
        if (LatestSnapshot is not { } snap) return;
        double latestRate = _rateHistory.Count == 0 ? 0 : _rateHistory[^1];
        LiveSummary = string.Format(
            T("stats_live_summary"),
            snap.CapturedAt.ToString("HH:mm:ss"),
            snap.Connections.Count,
            snap.Listeners.Count,
            snap.Processes.Count,
            latestRate);
    }

    private void UpdateRecordingLabels()
    {
        if (_loadedFile is null) return;
        RecFileInfo = string.Format(
            T("replay_file_info"),
            Path.GetFileName(_loadedPath),
            _loadedFile.Events.Count,
            _loadedFile.Keyframes.Count);
        RecSummary = string.Format(
            T("stats_rec_summary"),
            TimeSpan.FromSeconds(Math.Max(0, _recDuration)).ToString(@"hh\:mm\:ss"),
            _loadedFile.Events.Count,
            _loadedFile.Keyframes.Count,
            _loadedFile.Processes.Count,
            _recFileSizeKb);
    }

    private void UpdateStateDistribution(PortSnapshot snap)
    {
        int listen = 0, estab = 0, timeWait = 0, closeWait = 0, other = 0;
        foreach (var c in snap.Connections)
        {
            switch (c.State)
            {
                case "LISTEN": listen++; break;
                case "ESTABLISHED": estab++; break;
                case "TIME_WAIT": timeWait++; break;
                case "CLOSE_WAIT": closeWait++; break;
                default: other++; break;
            }
        }

        SetObservableValue(_stateListenVal, listen);
        SetObservableValue(_stateEstabVal, estab);
        SetObservableValue(_stateTimeWaitVal, timeWait);
        SetObservableValue(_stateCloseWaitVal, closeWait);
        SetObservableValue(_stateOtherVal, other);
    }

    private void UpdateTopProcess(PortSnapshot snap)
    {
        var countsByPid = new Dictionary<int, int>();
        foreach (var c in snap.Connections)
            countsByPid[c.Pid] = countsByPid.TryGetValue(c.Pid, out int n) ? n + 1 : 1;

        var top = countsByPid
            .OrderByDescending(kv => kv.Value)
            .Take(10)
            .ToList();

        var labels = new List<string>(top.Count);
        for (int i = 0; i < top.Count; i++)
        {
            var (pid, count) = top[i];
            string rawName = snap.Processes.TryGetValue(pid, out var p) && !string.IsNullOrWhiteSpace(p.Name)
                ? p.Name
                : $"PID {pid}";
            labels.Add(rawName.Length > 14 ? rawName[..13] + "…" : rawName);

            if (i < _topValues.Count)
            {
                SetObservableValue(_topValues[i], count);
            }
            else
            {
                _topValues.Add(new ObservableValue(count));
            }
        }

        while (_topValues.Count > top.Count)
            _topValues.RemoveAt(_topValues.Count - 1);

        if (_topXAxis.Labels is null || !labels.SequenceEqual(_topXAxis.Labels))
            _topXAxis.Labels = labels;
    }

    private void UpdateLiveTrend(int connectionCount)
    {
        _trendValues.Add(new ObservableValue(connectionCount));
        while (_trendValues.Count > LiveHistoryCapacity)
            _trendValues.RemoveAt(0);
    }

    private static void SetObservableValue(ObservableValue target, double value)
    {
        if (target.Value != value)
            target.Value = value;
    }

    private void RebuildRecordingCharts()
    {
        var palette = ChartPalette.Current;

        if (_recCounts is null || _recRateValues is null)
        {
            _recTrendXAxes = new List<Axis> { CreateAxis() };
            _recTrendYAxes = new List<Axis> { CreateYAxis() };
            _recEventXAxes = new List<Axis> { CreateAxis() };
            _recEventYAxes = new List<Axis> { CreateYAxis() };
            OnPropertyChanged(nameof(RecTrendXAxes));
            OnPropertyChanged(nameof(RecTrendYAxes));
            OnPropertyChanged(nameof(RecEventXAxes));
            OnPropertyChanged(nameof(RecEventYAxes));
            return;
        }

        double duration = _recDuration;
        int sampleCount = Math.Max(1, _recCounts.Count - 1);
        double rateStepSec = _recRateStepSeconds;

        _recTrendSeries = new List<ISeries>
        {
            new LineSeries<double>
            {
                Values = _recCounts.ToList(),
                Name = T("stats_legend_conns"),
                Stroke = new SolidColorPaint(palette.PrimarySeries) { StrokeThickness = 2 },
                Fill = new SolidColorPaint(palette.PrimaryAreaFill),
                GeometrySize = 0,
            },
        };
        _recTrendXAxes = new List<Axis>
        {
            CreateAxis(labeler: v => FormatSeconds(v * duration / sampleCount)),
        };
        _recTrendYAxes = new List<Axis> { CreateYAxis() };

        _recEventRateSeries = new List<ISeries>
        {
            new LineSeries<double>
            {
                Values = _recRateValues.ToList(),
                Name = T("stats_legend_rate"),
                Stroke = new SolidColorPaint(palette.TimeWait) { StrokeThickness = 2 },
                Fill = new SolidColorPaint(palette.RateAreaFill),
                GeometrySize = 0,
            },
        };
        _recEventXAxes = new List<Axis>
        {
            CreateAxis(labeler: v => FormatSeconds(v * rateStepSec)),
        };
        _recEventYAxes = new List<Axis> { CreateYAxis() };

        OnPropertyChanged(nameof(RecTrendSeries));
        OnPropertyChanged(nameof(RecTrendXAxes));
        OnPropertyChanged(nameof(RecTrendYAxes));
        OnPropertyChanged(nameof(RecEventRateSeries));
        OnPropertyChanged(nameof(RecEventXAxes));
        OnPropertyChanged(nameof(RecEventYAxes));
    }

    /// <summary>O(N) 字典聚合（按进程或按端口），无嵌套循环。</summary>
    private void BuildAggregate(ReplayState state)
    {
        AggregateRows.Clear();

        if (_dimension == AggDimension.Process)
        {
            var connByPid = new Dictionary<int, int>();
            foreach (var c in state.Connections)
            {
                if (c.Pid == 0) continue; // 排除内核残留（TIME_WAIT pid=0）
                connByPid[c.Pid] = connByPid.TryGetValue(c.Pid, out int n) ? n + 1 : 1;
            }

            var listenByPid = new Dictionary<int, int>();
            foreach (var l in state.Listeners)
            {
                if (l.Pid == 0) continue;
                listenByPid[l.Pid] = listenByPid.TryGetValue(l.Pid, out int n) ? n + 1 : 1;
            }

            var allPids = new HashSet<int>(connByPid.Keys);
            allPids.UnionWith(listenByPid.Keys);

            var rows = new List<RecordingAggregateRow>(allPids.Count);
            foreach (int pid in allPids)
            {
                state.Processes.TryGetValue(pid, out var p);
                rows.Add(new RecordingAggregateRow
                {
                    Primary = p?.Name ?? $"PID {pid}",
                    Secondary = p?.Path ?? "",
                    ConnCount = connByPid.GetValueOrDefault(pid),
                    ListenCount = listenByPid.GetValueOrDefault(pid),
                });
            }

            rows.Sort((a, b) =>
            {
                int cmp = (b.ConnCount + b.ListenCount).CompareTo(a.ConnCount + a.ListenCount);
                return cmp != 0 ? cmp : b.ConnCount.CompareTo(a.ConnCount);
            });

            foreach (var row in rows)
                AggregateRows.Add(row);
        }
        else
        {
            var connByPort = new Dictionary<int, int>();
            foreach (var c in state.Connections)
            {
                if (c.Pid == 0) continue;
                if (c.LocalPort != 0)
                    connByPort[c.LocalPort] = connByPort.TryGetValue(c.LocalPort, out int n) ? n + 1 : 1;
                if (c.RemotePort is { } rp && rp != 0 && rp != c.LocalPort)
                    connByPort[rp] = connByPort.TryGetValue(rp, out int m) ? m + 1 : 1;
            }

            var listenByPort = new Dictionary<int, int>();
            var ownerPidByPort = new Dictionary<int, int>();
            foreach (var l in state.Listeners)
            {
                if (l.Port == 0) continue;
                listenByPort[l.Port] = listenByPort.TryGetValue(l.Port, out int n) ? n + 1 : 1;
                ownerPidByPort.TryAdd(l.Port, l.Pid);
            }

            var allPorts = new HashSet<int>(connByPort.Keys);
            allPorts.UnionWith(listenByPort.Keys);

            var rows = new List<RecordingAggregateRow>(allPorts.Count);
            foreach (int port in allPorts)
            {
                string ownerName = "-";
                if (ownerPidByPort.TryGetValue(port, out int ownerPid) &&
                    state.Processes.TryGetValue(ownerPid, out var op) &&
                    !string.IsNullOrWhiteSpace(op.Name))
                {
                    ownerName = op.Name;
                }

                rows.Add(new RecordingAggregateRow
                {
                    Primary = port.ToString(),
                    Secondary = ownerName,
                    ConnCount = connByPort.GetValueOrDefault(port),
                    ListenCount = listenByPort.GetValueOrDefault(port),
                });
            }

            rows.Sort((a, b) =>
            {
                int cmp = (b.ConnCount + b.ListenCount).CompareTo(a.ConnCount + a.ListenCount);
                return cmp != 0 ? cmp : b.ConnCount.CompareTo(a.ConnCount);
            });

            foreach (var row in rows)
                AggregateRows.Add(row);
        }
    }

    private static Axis CreateAxis(
        IList<string>? labels = null,
        Func<double, string>? labeler = null,
        bool showSeparators = true)
    {
        var palette = ChartPalette.Current;
        var axis = new Axis
        {
            TextSize = 11,
            LabelsPaint = CreateTextPaint(palette.AxisText),
            SeparatorsPaint = showSeparators
                ? new SolidColorPaint(palette.Separator) { StrokeThickness = 1 }
                : null,
        };
        if (labels is not null) axis.Labels = labels;
        if (labeler is not null) axis.Labeler = labeler;
        return axis;
    }

    private static Axis CreateYAxis()
    {
        var palette = ChartPalette.Current;
        return new Axis
        {
            MinLimit = 0,
            TextSize = 11,
            LabelsPaint = CreateTextPaint(palette.AxisText),
            SeparatorsPaint = new SolidColorPaint(palette.Separator) { StrokeThickness = 1 },
        };
    }

    private static SolidColorPaint CreateTextPaint(SKColor color) =>
        new(color) { SKTypeface = ChartTypeface };

    private static string FormatSeconds(double s)
    {
        if (double.IsNaN(s) || double.IsInfinity(s) || s < 0) return "";
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }

    /// <summary>冷色调 MD3 + Metro 扁平图表调色板（同步深色 / 浅色主题）。</summary>
    private readonly record struct ChartPalette(
        SKColor AxisText,
        SKColor Separator,
        SKColor LegendText,
        SKColor TooltipText,
        SKColor TooltipBg,
        SKColor Listen,
        SKColor Established,
        SKColor TimeWait,
        SKColor CloseWait,
        SKColor Other,
        SKColor PrimarySeries,
        SKColor PrimaryAreaFill,
        SKColor RateAreaFill)
    {
        private static readonly ChartPalette Dark = new(
            AxisText: new SKColor(0xA0, 0xA6, 0xB0),
            Separator: new SKColor(0x2E, 0x32, 0x38),
            LegendText: new SKColor(0xEA, 0xEC, 0xEF),
            TooltipText: new SKColor(0xEA, 0xEC, 0xEF),
            TooltipBg: new SKColor(0x20, 0x22, 0x26),
            Listen: new SKColor(0x6B, 0xBF, 0x8A),
            Established: new SKColor(0x7D, 0xA7, 0xD9),
            TimeWait: new SKColor(0xD4, 0xA3, 0x59),
            CloseWait: new SKColor(0xD6, 0x6B, 0x6B),
            Other: new SKColor(0x7D, 0x84, 0x90),
            PrimarySeries: new SKColor(0x7D, 0xA7, 0xD9),
            PrimaryAreaFill: new SKColor(0x7D, 0xA7, 0xD9, 0x20),
            RateAreaFill: new SKColor(0xD4, 0xA3, 0x59, 0x1E));

        private static readonly ChartPalette Light = new(
            AxisText: new SKColor(0x52, 0x58, 0x64),
            Separator: new SKColor(0xD6, 0xD9, 0xDF),
            LegendText: new SKColor(0x18, 0x1A, 0x1E),
            TooltipText: new SKColor(0x18, 0x1A, 0x1E),
            TooltipBg: new SKColor(0xFF, 0xFF, 0xFF),
            Listen: new SKColor(0x2E, 0x7D, 0x52),
            Established: new SKColor(0x2B, 0x5B, 0x8C),
            TimeWait: new SKColor(0xA6, 0x6D, 0x1F),
            CloseWait: new SKColor(0xB8, 0x3B, 0x3B),
            Other: new SKColor(0x88, 0x90, 0x9E),
            PrimarySeries: new SKColor(0x2B, 0x5B, 0x8C),
            PrimaryAreaFill: new SKColor(0x2B, 0x5B, 0x8C, 0x18),
            RateAreaFill: new SKColor(0xA6, 0x6D, 0x1F, 0x16));

        public static ChartPalette Current => App.IsDarkTheme ? Dark : Light;
    }
}
