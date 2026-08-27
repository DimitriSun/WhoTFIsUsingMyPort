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
    public string Label => $"{Ts:HH:mm:ss} · {Connects} 新连接";
}

/// <summary>
/// 回放引擎：基于录制文件（关键帧 + 增量事件）重建任意时刻的状态。
/// 重建策略：取 t 之前最近关键帧为基线，按时间顺序应用 (基线, t] 的事件。
/// </summary>
public sealed class ReplayEngine
{
    private readonly List<RecEvent> _events;
    private readonly List<(DateTime Ts, RecKeyframe K)> _keyframes;
    private readonly Dictionary<int, RecProcess> _procs = new();
    private readonly List<TimelineMarker> _markers;

    public ReplayEngine(RecordingFile file)
    {
        _events = file.Events.OrderBy(e => ParseTs(e.Ts)).ToList();
        _keyframes = file.Keyframes
            .Select(k => (Ts: ParseTs(k.Ts), K: k))
            .OrderBy(x => x.Ts)
            .ToList();

        foreach (var p in file.Processes) _procs[p.Pid] = p;
        foreach (var k in _keyframes)
            if (k.K.Procs is not null)
                foreach (var p in k.K.Procs) _procs[p.Pid] = p;

        _markers = _events.Where(e => e.Ty == "connect")
            .GroupBy(e => ParseTs(e.Ts).Ticks / TimeSpan.TicksPerSecond)
            .Select(g => new TimelineMarker
            {
                Ts = new DateTime(g.Key * TimeSpan.TicksPerSecond),
                Connects = g.Count(),
            })
            .Where(m => m.Connects >= 3)
            .ToList();

        var first = _events.Count > 0 ? ParseTs(_events[0].Ts)
            : _keyframes.Count > 0 ? _keyframes[0].Ts : DateTime.Now;
        var last = _events.Count > 0 ? ParseTs(_events[^1].Ts) : first;
        StartTime = first;
        EndTime = last > first ? last : first;
    }

    public DateTime StartTime { get; }
    public DateTime EndTime { get; }
    public IReadOnlyList<TimelineMarker> Markers => _markers;
    public IReadOnlyList<RecEvent> Events => _events;

    public ReplayState Reconstruct(DateTime t)
    {
        var state = new ReplayState { Ts = t };
        DateTime baseTs = DateTime.MinValue;

        for (int i = _keyframes.Count - 1; i >= 0; i--)
        {
            if (_keyframes[i].Ts <= t)
            {
                var k = _keyframes[i];
                baseTs = k.Ts;
                if (k.K.Conns is not null)
                    foreach (var c in k.K.Conns) state.Connections.Add(ToConn(c));
                if (k.K.Listeners is not null)
                    foreach (var l in k.K.Listeners)
                        state.Listeners.Add(new ListenerInfo(
                            l.Proto == "udp" ? Protocol.Udp : Protocol.Tcp,
                            IPAddress.Parse(l.Addr), l.Port, l.Pid, l.Addr.Contains(':')));
                if (k.K.Procs is not null)
                    foreach (var p in k.K.Procs) state.Processes[p.Pid] = ToProc(p);
                break;
            }
        }

        foreach (var e in _events)
        {
            var et = ParseTs(e.Ts);
            if (et <= baseTs) continue;
            if (et > t) break;
            Apply(state, e);
        }

        // 进程详情用"最后已知"补齐（P 行无时间戳，取最新）
        foreach (var (pid, p) in _procs)
            if (!state.Processes.ContainsKey(pid))
                state.Processes[pid] = ToProc(p);

        return state;
    }

    private static void Apply(ReplayState state, RecEvent e)
    {
        switch (e.Ty)
        {
            case "connect":
            {
                var key = ConnKeyOf(e);
                if (!state.Connections.Any(c => ConnKeyOf(c) == key))
                    state.Connections.Add(ToConn(e));
                break;
            }
            case "close":
            {
                var key = ConnKeyOf(e);
                state.Connections.RemoveAll(c => ConnKeyOf(c) == key);
                break;
            }
            case "listen_start":
            {
                var key = ListenKeyOf(e);
                if (!state.Listeners.Any(l => ListenKeyOf(l) == key))
                    state.Listeners.Add(new ListenerInfo(
                        e.Proto == "udp" ? Protocol.Udp : Protocol.Tcp,
                        IPAddress.Parse(e.La), e.Lp, e.Pid, e.La.Contains(':')));
                break;
            }
            case "listen_stop":
            {
                var key = ListenKeyOf(e);
                state.Listeners.RemoveAll(l => ListenKeyOf(l) == key);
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

    private static (string, string, int, string, int, int) ConnKeyOf(ConnectionInfo c) =>
        (ProtoName(c.Protocol), c.LocalAddress.ToString(), c.LocalPort,
         c.RemoteAddress?.ToString() ?? "", c.RemotePort ?? 0, c.Pid);

    private static (string, string, int, string, int, int) ConnKeyOf(RecEvent e) =>
        (e.Proto, e.La, e.Lp, e.Ra ?? "", e.Rp ?? 0, e.Pid);

    private static (string, string, int, int) ListenKeyOf(ListenerInfo l) =>
        (ProtoName(l.Protocol), l.Address.ToString(), l.Port, l.Pid);

    private static (string, string, int, int) ListenKeyOf(RecEvent e) =>
        (e.Proto, e.La, e.Lp, e.Pid);

    private static string ProtoName(Protocol p) => p == Protocol.Tcp ? "tcp" : "udp";

    private static DateTime ParseTs(string s) => DateTimeOffset.Parse(s).LocalDateTime;
}
