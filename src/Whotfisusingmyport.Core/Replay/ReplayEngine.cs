using System.Net;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Recording;

namespace Whotfisusingmyport.Core.Replay;

/// <summary>某个时刻重建出的完整状态（时间切片）。</summary>
public sealed class ReplayState
{
    public DateTime Ts { get; init; }
    public List<ConnectionInfo> Connections { get; } = new();
    public List<ListenerInfo> Listeners { get; } = new();
    public Dictionary<int, ProcessDetail> Processes { get; } = new();
}

/// <summary>时间轴事件标记（如连接突增）。</summary>
public sealed class TimelineMarker
{
    public required DateTime Ts { get; init; }
    public required int Connects { get; init; }
    public string Label => $"{Ts:HH:mm:ss} · +{Connects}";
}

/// <summary>
/// 回放引擎：基于录制文件（关键帧 + 增量事件）重建任意时刻的状态。
/// 重建策略：二分查找 t 之前最近关键帧为基线，二分定位首条 > 基线的事件，
/// 通过字典 O(1) 增量应用 (基线, t] 的事件。
/// </summary>
public sealed class ReplayEngine
{
    private readonly (DateTime Ts, RecEvent Ev)[] _sortedEvents;
    private readonly RecEvent[] _events;
    private readonly List<(DateTime Ts, RecKeyframe K)> _keyframes;
    private readonly Dictionary<int, RecProcess> _procs = new();
    private readonly List<TimelineMarker> _markers;

    public ReplayEngine(RecordingFile file)
    {
        _sortedEvents = file.Events
            .Select(e => (Ts: ParseTs(e.Ts), Ev: e))
            .OrderBy(x => x.Ts)
            .ToArray();
        _events = Array.ConvertAll(_sortedEvents, x => x.Ev);

        _keyframes = file.Keyframes
            .Select(k => (Ts: ParseTs(k.Ts), K: k))
            .OrderBy(x => x.Ts)
            .ToList();

        foreach (var p in file.Processes) _procs[p.Pid] = p;
        foreach (var k in _keyframes)
            if (k.K.Procs is not null)
                foreach (var p in k.K.Procs) _procs[p.Pid] = p;

        _markers = _sortedEvents
            .Where(x => x.Ev.Ty == "connect")
            .GroupBy(x => x.Ts.Ticks / TimeSpan.TicksPerSecond)
            .Select(g => new TimelineMarker
            {
                Ts = new DateTime(g.Key * TimeSpan.TicksPerSecond),
                Connects = g.Count(),
            })
            .Where(m => m.Connects >= 3)
            .ToList();

        DateTime? first = null;
        DateTime? last = null;
        if (_sortedEvents.Length > 0)
        {
            first = _sortedEvents[0].Ts;
            last = _sortedEvents[^1].Ts;
        }
        if (_keyframes.Count > 0)
        {
            if (first is null || _keyframes[0].Ts < first.Value) first = _keyframes[0].Ts;
            if (last is null || _keyframes[^1].Ts > last.Value) last = _keyframes[^1].Ts;
        }

        StartTime = first ?? DateTime.Now;
        EndTime = last.HasValue && last.Value > StartTime ? last.Value : StartTime;
    }

    public DateTime StartTime { get; }
    public DateTime EndTime { get; }
    public IReadOnlyList<TimelineMarker> Markers => _markers;
    public IReadOnlyList<RecEvent> Events => _events;

    public ReplayState Reconstruct(DateTime t)
    {
        var state = new ReplayState { Ts = t };
        var connMap = new Dictionary<(string, string, int, string, int, int), ConnectionInfo>();
        var listenMap = new Dictionary<(string, string, int, int), ListenerInfo>();
        DateTime baseTs = DateTime.MinValue;

        int kfIdx = FindLatestKeyframeIndex(t);
        if (kfIdx >= 0)
        {
            var k = _keyframes[kfIdx];
            baseTs = k.Ts;
            if (k.K.Conns is not null)
            {
                foreach (var c in k.K.Conns)
                    connMap[ConnKeyOf(c)] = ToConn(c);
            }
            if (k.K.Listeners is not null)
            {
                foreach (var l in k.K.Listeners)
                {
                    listenMap[(l.Proto, l.Addr, l.Port, l.Pid)] = new ListenerInfo(
                        l.Proto == "udp" ? Protocol.Udp : Protocol.Tcp,
                        IPAddress.Parse(l.Addr), l.Port, l.Pid, l.Addr.Contains(':'));
                }
            }
            if (k.K.Procs is not null)
                foreach (var p in k.K.Procs) state.Processes[p.Pid] = ToProc(p);
        }

        int startIdx = FindFirstEventAfter(baseTs);
        for (int i = startIdx; i < _sortedEvents.Length; i++)
        {
            var (et, e) = _sortedEvents[i];
            if (et > t) break;
            Apply(connMap, listenMap, e);
        }

        state.Connections.AddRange(connMap.Values);
        state.Listeners.AddRange(listenMap.Values);

        // 进程详情用"最后已知"补齐（P 行无时间戳，取最新）
        foreach (var (pid, p) in _procs)
            if (!state.Processes.ContainsKey(pid))
                state.Processes[pid] = ToProc(p);

        return state;
    }

    /// <summary>
    /// 单次线性扫描时间轴，以 O(E + K) 采样连接数曲线，避免重复调用 Reconstruct。
    /// </summary>
    public IReadOnlyList<double> SampleConnectionCounts(int sampleCount)
    {
        if (sampleCount <= 0) return Array.Empty<double>();

        var samples = new double[sampleCount];
        var activeConns = new HashSet<(string, string, int, string, int, int)>();
        long totalTicks = (EndTime - StartTime).Ticks;

        int kfPtr = 0;
        int evPtr = 0;

        for (int s = 0; s < sampleCount; s++)
        {
            DateTime t = sampleCount == 1 || totalTicks <= 0
                ? StartTime
                : s == sampleCount - 1
                    ? EndTime
                    : StartTime.AddTicks((long)(totalTicks * (s / (double)(sampleCount - 1))));

            int latestKf = -1;
            while (kfPtr < _keyframes.Count && _keyframes[kfPtr].Ts <= t)
            {
                latestKf = kfPtr;
                kfPtr++;
            }

            if (latestKf >= 0)
            {
                var k = _keyframes[latestKf];
                activeConns.Clear();
                if (k.K.Conns is not null)
                {
                    foreach (var c in k.K.Conns)
                        activeConns.Add(ConnKeyOf(c));
                }

                while (evPtr < _sortedEvents.Length && _sortedEvents[evPtr].Ts <= k.Ts)
                    evPtr++;
            }

            while (evPtr < _sortedEvents.Length && _sortedEvents[evPtr].Ts <= t)
            {
                var e = _sortedEvents[evPtr].Ev;
                if (e.Ty == "connect")
                    activeConns.Add(ConnKeyOf(e));
                else if (e.Ty == "close")
                    activeConns.Remove(ConnKeyOf(e));
                evPtr++;
            }

            samples[s] = activeConns.Count;
        }

        return samples;
    }

    private int FindLatestKeyframeIndex(DateTime t)
    {
        int lo = 0, hi = _keyframes.Count - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (_keyframes[mid].Ts <= t)
            {
                ans = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return ans;
    }

    private int FindFirstEventAfter(DateTime baseTs)
    {
        int lo = 0, hi = _sortedEvents.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (_sortedEvents[mid].Ts <= baseTs)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    private static void Apply(
        Dictionary<(string, string, int, string, int, int), ConnectionInfo> connMap,
        Dictionary<(string, string, int, int), ListenerInfo> listenMap,
        RecEvent e)
    {
        switch (e.Ty)
        {
            case "connect":
            {
                connMap.TryAdd(ConnKeyOf(e), ToConn(e));
                break;
            }
            case "close":
            {
                connMap.Remove(ConnKeyOf(e));
                break;
            }
            case "listen_start":
            {
                listenMap.TryAdd(ListenKeyOf(e), new ListenerInfo(
                    e.Proto == "udp" ? Protocol.Udp : Protocol.Tcp,
                    IPAddress.Parse(e.La), e.Lp, e.Pid, e.La.Contains(':')));
                break;
            }
            case "listen_stop":
            {
                listenMap.Remove(ListenKeyOf(e));
                break;
            }
        }
    }

    private static ConnectionInfo ToConn(RecEvent e) => new(
        e.Proto == "udp" ? Protocol.Udp : Protocol.Tcp,
        IPAddress.Parse(e.La), e.Lp,
        e.Ra is null ? null : IPAddress.Parse(e.Ra), e.Rp,
        e.State ?? "UNKNOWN", e.Pid, e.La.Contains(':'));

    private static ProcessDetail ToProc(RecProcess p) => new(
        p.Pid, p.Name, p.Path, p.Cmd,
        p.StartedAt is null ? null : DateTimeOffset.Parse(p.StartedAt).LocalDateTime);

    private static (string, string, int, string, int, int) ConnKeyOf(RecEvent e) =>
        (e.Proto, e.La, e.Lp, e.Ra ?? "", e.Rp ?? 0, e.Pid);

    private static (string, string, int, int) ListenKeyOf(RecEvent e) =>
        (e.Proto, e.La, e.Lp, e.Pid);

    private static DateTime ParseTs(string s) => DateTimeOffset.Parse(s).LocalDateTime;
}
