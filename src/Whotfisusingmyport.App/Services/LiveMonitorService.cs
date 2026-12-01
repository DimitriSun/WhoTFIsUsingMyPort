using Avalonia.Threading;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Recording;

namespace Whotfisusingmyport.App.Services;

/// <summary>
/// 全局单一实时采集与录制协调服务：
/// 所有标签页（端口列表 / 拓扑 / 统计 / 侦探 / 托盘状态）共享同一份快照流，
/// 彻底避免多处独立实例化 PortCollector 重复扫描系统 WMI。
/// </summary>
public sealed class LiveMonitorService : IDisposable
{
    private readonly PortCollector _collector = new();
    private readonly SnapshotDiff _liveDiff = new();
    private readonly Recorder _recorder = new();
    private readonly DispatcherTimer _timer;
    private bool _refreshing;
    private bool _autoRefresh = true;
    private bool _disposed;

    public PortCollector Collector => _collector;
    public ConnectionCounter Counter { get; } = new();
    public Recorder Recorder => _recorder;
    public PortSnapshot? LatestSnapshot { get; private set; }
    public int LastNewConnects { get; private set; }
    public bool IsRecording => _recorder.IsRecording;

    public bool AutoRefresh
    {
        get => _autoRefresh;
        set
        {
            if (_autoRefresh == value) return;
            _autoRefresh = value;
            _timer.IsEnabled = value;
        }
    }

    public event Action<PortSnapshot, int>? SnapshotCaptured;
    public event Action<string>? CaptureError;
    public event Action? RecordingStateChanged;

    public LiveMonitorService()
    {
        _timer = new DispatcherTimer(
            TimeSpan.FromSeconds(1),
            DispatcherPriority.Background,
            async (_, _) => await RefreshAsync());
        _timer.Start();
    }

    public async Task<PortSnapshot?> RefreshAsync()
    {
        if (_disposed || _refreshing) return LatestSnapshot;
        _refreshing = true;
        try
        {
            var snap = await Task.Run(() => _collector.Capture());
            if (_disposed) return null;

            var diff = _liveDiff.Push(snap);
            int connects = diff.Events.Count(e => e.Ty == "connect");
            int closes = diff.Events.Count(e => e.Ty == "close");
            Counter.Tick(connects, closes, snap.Connections.Count);

            LatestSnapshot = snap;
            LastNewConnects = connects;
            SnapshotCaptured?.Invoke(snap, connects);
            return snap;
        }
        catch (Exception ex)
        {
            CaptureError?.Invoke(ex.Message);
            return null;
        }
        finally
        {
            _refreshing = false;
        }
    }

    public void StartRecording()
    {
        if (_recorder.IsRecording) return;
        var s = AppSettings.Load();
        var dir = s.RecordingDirectory;
        if (!Path.IsPathRooted(dir))
            dir = Path.Combine(AppContext.BaseDirectory, dir);

        _recorder.Start(new RecorderOptions
        {
            Directory = dir,
            Interval = TimeSpan.FromSeconds(Math.Max(0.2, s.IntervalSeconds)),
            KeyframeInterval = TimeSpan.FromSeconds(30),
        });
        RecordingStateChanged?.Invoke();
    }

    public void StopRecording()
    {
        if (!_recorder.IsRecording) return;
        _recorder.Stop();
        RecordingStateChanged?.Invoke();
    }

    public IReadOnlyList<string> ServicesForPid(int pid) => _collector.ServicesForPid(pid);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        if (_recorder.IsRecording)
            _recorder.Stop();
        _recorder.Dispose();
    }
}
