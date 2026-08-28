using System.Collections.ObjectModel;
using Avalonia.Threading;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Collectors;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Recording;

namespace Whotfisusingmyport.App.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly PortCollector _collector = new();
    private readonly ServiceMapper _services = new();
    private readonly DispatcherTimer _timer;
    private readonly SnapshotDiff _liveDiff = new();
    private readonly Recorder _recorder = new();
    private List<PortRowViewModel> _allRows = new();
    private string? _searchText;
    private bool _onlyListening;
    private bool _autoRefresh = true;
    private string _status = Localization.Instance.Get("status_ready");
    private string _recordingStatus = Localization.Instance.Get("status_not_recording");
    private bool _refreshing;
    private bool _isRecording;

    public ObservableCollection<PortRowViewModel> Rows { get; } = new();

    /// <summary>刷新/过滤前后触发（供 UI 保持滚动位置）。</summary>
    public event Action? RowsUpdating;
    public event Action? RowsUpdated;

    /// <summary>实时连接计数（所有刷新共用）。</summary>
    public ConnectionCounter Counter { get; } = new();

    public string? SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) ApplyFilter(); }
    }

    public bool OnlyListening
    {
        get => _onlyListening;
        set { if (Set(ref _onlyListening, value)) ApplyFilter(); }
    }

    public bool AutoRefresh
    {
        get => _autoRefresh;
        set
        {
            if (Set(ref _autoRefresh, value) && _timer is not null)
                _timer.IsEnabled = value;
        }
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public string RecordingStatus
    {
        get => _recordingStatus;
        set => Set(ref _recordingStatus, value);
    }

    public bool IsRecording
    {
        get => _isRecording;
        set => Set(ref _isRecording, value);
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand StartRecordingCommand { get; }
    public RelayCommand StopRecordingCommand { get; }

    public MainWindowViewModel()
    {
        RefreshCommand = new RelayCommand(async () => await RefreshAsync());
        StartRecordingCommand = new RelayCommand(StartRecording);
        StopRecordingCommand = new RelayCommand(StopRecording);
        _timer = new DispatcherTimer(
            TimeSpan.FromSeconds(1),
            DispatcherPriority.Background,
            async (_, _) => await RefreshAsync());
        _timer.Start();
        _ = RefreshAsync();

        Localization.Instance.LanguageChanged += () =>
        {
            if (IsRecording) UpdateRecordingStatus();
            else RecordingStatus = L10n.StatusNotRecording;
        };
    }

    // ---------- 录制控制 ----------

    public void StartRecording()
    {
        if (IsRecording) return;
        var s = AppSettings.Load();
        var dir = s.RecordingDirectory;
        if (!Path.IsPathRooted(dir))
            dir = Path.Combine(AppContext.BaseDirectory, dir);

        _recorder.Start(new RecorderOptions
        {
            Directory = dir,
            Interval = TimeSpan.FromSeconds(Math.Max(0.1, s.IntervalSeconds)),
            KeyframeInterval = TimeSpan.FromSeconds(30),
        });
        IsRecording = true;
        UpdateRecordingStatus();
    }

    public void StopRecording()
    {
        if (!IsRecording) return;
        _recorder.Stop();
        IsRecording = false;
        RecordingStatus = string.Format(L10n.StatusStopped,
            Path.GetFileName(_recorder.CurrentFilePath),
            _recorder.Counter.TotalConnects,
            _recorder.Counter.TotalCloses);
    }

    private void UpdateRecordingStatus()
    {
        if (!IsRecording || _recorder.CurrentFilePath is null) return;
        var elapsed = DateTime.Now - _recorder.StartedAt;
        RecordingStatus = string.Format(L10n.StatusRecording,
            elapsed.ToString(@"mm\:ss"),
            Path.GetFileName(_recorder.CurrentFilePath),
            _recorder.Counter.TotalConnects,
            _recorder.Counter.TotalCloses);
    }

    // ---------- 刷新 ----------

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var snap = await Task.Run(() =>
            {
                var s = _collector.Capture();
                _services.RefreshIfStale();
                return s;
            });

            var diff = _liveDiff.Push(snap);
            Counter.Tick(
                diff.Events.Count(e => e.Ty == "connect"),
                diff.Events.Count(e => e.Ty == "close"),
                snap.Connections.Count);

            _allRows = snap.Connections
                .Select(c => new PortRowViewModel(
                    c,
                    snap.Processes.TryGetValue(c.Pid, out var p) ? p : null,
                    _services.ForPid(c.Pid)))
                .ToList();
            ApplyFilter();

            Status = string.Format(L10n.StatusUpdated,
                snap.CapturedAt.ToString("HH:mm:ss"),
                snap.Connections.Count,
                snap.Listeners.Count,
                Counter.ConnectsPerMinute,
                Counter.TotalConnects);
            UpdateRecordingStatus();
        }
        catch (Exception ex)
        {
            Status = string.Format(L10n.StatusCaptureFailed, ex.Message);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ApplyFilter()
    {
        RowsUpdating?.Invoke();

        var q = _searchText?.Trim();
        IEnumerable<PortRowViewModel> rows = _allRows;

        if (_onlyListening)
            rows = rows.Where(r => r.State == "LISTEN");

        if (!string.IsNullOrEmpty(q))
        {
            rows = rows.Where(r =>
                r.LocalPort.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Pid.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.ProcessPath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Local.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Remote.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Services.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = rows.ToList();
        UpdateCollection(Rows, filtered);

        RowsUpdated?.Invoke();
    }

    /// <summary>
    /// 增量更新集合：内容不变的行复用旧对象（DataGrid 不重建这些行 → 滚动位置自然保持）。
    /// </summary>
    private static void UpdateCollection(ObservableCollection<PortRowViewModel> target, List<PortRowViewModel> source)
    {
        // 1. 移除已消失的行
        var sourceSet = new HashSet<PortRowViewModel>(source);
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!sourceSet.Contains(target[i]))
                target.RemoveAt(i);
        }

        // 2. 调整顺序 + 插入新增行（内容相等的旧行保留）
        int ti = 0;
        for (int si = 0; si < source.Count; si++)
        {
            var item = source[si];
            if (ti < target.Count && target[ti].Equals(item)) { ti++; continue; }
            int found = -1;
            for (int j = ti; j < target.Count; j++)
            {
                if (target[j].Equals(item)) { found = j; break; }
            }
            if (found >= 0)
            {
                target.Move(found, ti);
                ti++;
            }
            else
            {
                target.Insert(ti, item);
                ti++;
            }
        }
        while (target.Count > source.Count) target.RemoveAt(target.Count - 1);
    }
}
