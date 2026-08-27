using Whotfisusingmyport.Core.Collectors;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Recording;

/// <summary>录制选项。</summary>
public sealed class RecorderOptions
{
    /// <summary>录制文件目录（默认程序根目录下 recordings）。</summary>
    public string Directory { get; init; } = "recordings";

    /// <summary>采集间隔。</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>关键帧间隔。</summary>
    public TimeSpan KeyframeInterval { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// 流式录制引擎：开始即落盘、边采边写、500ms flush、中断可读（JSONL + 容忍尾行残缺）。
/// 首帧为关键帧基线，之后只记 diff 事件。
/// </summary>
public sealed class Recorder : IDisposable
{
    private readonly PortCollector _collector = new();
    private readonly SnapshotDiff _diff = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private RecordingWriter? _writer;
    private readonly object _gate = new();
    private DateTime _lastKeyframe;
    private bool _wroteBaseline;

    public bool IsRecording { get; private set; }
    public string? CurrentFilePath { get; private set; }
    public DateTime StartedAt { get; private set; }
    public RecorderOptions Options { get; private set; } = new();
    public ConnectionCounter Counter { get; } = new();

    public void Start(RecorderOptions options)
    {
        lock (_gate)
        {
            if (IsRecording) return;
            Options = options;

            var dir = options.Directory;
            if (string.IsNullOrWhiteSpace(dir)) dir = "recordings";
            Directory.CreateDirectory(dir);

            var path = System.IO.Path.Combine(dir, $"ports_{DateTime.Now:yyyyMMdd_HHmmss}.jsonl");
            _writer = new RecordingWriter(path);
            CurrentFilePath = path;
            StartedAt = DateTime.Now;
            _writer.WriteHeader(new RecHeader(
                Environment.MachineName,
                Environment.OSVersion.VersionString,
                TimeZoneInfo.Local.Id,
                options.Interval.TotalSeconds,
                StartedAt.ToString("o")));

            _lastKeyframe = DateTime.UtcNow;
            _wroteBaseline = false;
            IsRecording = true;
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => Loop(_cts.Token));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!IsRecording) return;
            _cts!.Cancel();
            try { _loop?.Wait(3000); } catch { /* 忽略取消异常 */ }
            _writer?.Flush(true);
            _writer?.Dispose();
            _writer = null;
            IsRecording = false;
        }
    }

    private void Loop(CancellationToken ct)
    {
        var interval = Options.Interval;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var snap = _collector.Capture();
                var diff = _diff.Push(snap);
                var writer = _writer;
                if (writer is not null)
                {
                    foreach (var p in diff.Processes) writer.WriteProcess(p);
                    foreach (var e in diff.Events) writer.WriteEvent(e);
                    // 首帧必须写关键帧基线（否则回放前 30 秒无状态可重建）
                    if (!_wroteBaseline || DateTime.UtcNow - _lastKeyframe >= Options.KeyframeInterval)
                    {
                        writer.WriteKeyframe(KeyframeFrom(snap));
                        _wroteBaseline = true;
                        _lastKeyframe = DateTime.UtcNow;
                    }
                    if (DateTime.UtcNow - writer.LastFlush >= TimeSpan.FromMilliseconds(500))
                        writer.Flush();
                }
                Counter.Tick(
                    diff.Events.Count(e => e.Ty == "connect"),
                    diff.Events.Count(e => e.Ty == "close"),
                    snap.Connections.Count);
            }
            catch
            {
                // 单次采集失败不中断录制
            }

            try { Task.Delay(interval, ct).Wait(ct); }
            catch { break; }
        }
    }

    private static RecKeyframe KeyframeFrom(PortSnapshot snap)
    {
        var ts = snap.CapturedAt.ToString("o");
        var conns = snap.Connections
            .Select(c => new RecEvent(ts, "conn", ProtoName(c.Protocol),
                c.LocalAddress.ToString(), c.LocalPort,
                c.RemoteAddress?.ToString(), c.RemotePort, c.State, c.Pid))
            .ToList();
        var listeners = snap.Listeners
            .Select(l => new RecKeyListener(ProtoName(l.Protocol), l.Address.ToString(), l.Port, l.Pid))
            .ToList();
        var procs = snap.Processes.Values
            .Select(p => new RecProcess(p.Pid, p.Name, p.Path, p.CommandLine, p.StartTime?.ToString("o")))
            .ToList();
        return new RecKeyframe(ts, conns, listeners, procs);
    }

    private static string ProtoName(Protocol p) => p == Protocol.Tcp ? "tcp" : "udp";

    public void Dispose() => Stop();
}
