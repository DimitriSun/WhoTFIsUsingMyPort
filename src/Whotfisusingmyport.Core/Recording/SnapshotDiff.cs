using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Recording;

/// <summary>
/// 快照 diff：对比前后两次快照，产出 connect/close/listen_start/listen_stop 事件。
/// 身份键 = (协议, 本地地址, 本地端口, 远程地址, 远程端口, PID)。
/// </summary>
public sealed class SnapshotDiff
{
    private readonly Dictionary<(string, string, int, string, int, int), ConnectionInfo> _prev = new();
    private readonly Dictionary<(string, string, int, int), ListenerInfo> _prevListeners = new();
    private readonly Dictionary<int, ProcessDetail> _prevProcs = new();

    /// <summary>是否首个快照（基线）。基线只建索引，不发事件。</summary>
    public bool IsBaseline { get; private set; } = true;

    /// <summary>重置 diff 状态，下次 Push 将重新建立基线。</summary>
    public void Reset()
    {
        _prev.Clear();
        _prevListeners.Clear();
        _prevProcs.Clear();
        IsBaseline = true;
    }

    public DiffResult Push(PortSnapshot snap)
    {
        var ts = snap.CapturedAt.ToString("o");
        var events = new List<RecEvent>();
        var procs = new List<RecProcess>();

        var cur = new Dictionary<(string, string, int, string, int, int), ConnectionInfo>();
        foreach (var c in snap.Connections)
        {
            // 忽略：LISTEN 行由监听 diff 处理（避免 connect/listen_start 重复计数）；
            // TIME_WAIT/DELETE_TCB 为内核残留（PID 翻转 0 会产生假 connect/close 对）
            if (c.IsListening || c.State is "TIME_WAIT" or "DELETE_TCB") continue;
            cur[ConnKey(c)] = c;
        }

        if (!IsBaseline)
        {
            foreach (var (k, c) in cur)
            {
                if (!_prev.ContainsKey(k))
                    events.Add(new RecEvent(ts, "connect", ProtoName(c.Protocol),
                        c.LocalAddress.ToString(), c.LocalPort,
                        c.RemoteAddress?.ToString(), c.RemotePort,
                        c.State, c.Pid));
            }
            foreach (var (k, c) in _prev)
            {
                if (!cur.ContainsKey(k))
                    events.Add(new RecEvent(ts, "close", ProtoName(c.Protocol),
                        c.LocalAddress.ToString(), c.LocalPort,
                        c.RemoteAddress?.ToString(), c.RemotePort,
                        null, c.Pid));
            }
            _prev.Clear();
            foreach (var (k, v) in cur) _prev[k] = v;

            var curListeners = new Dictionary<(string, string, int, int), ListenerInfo>();
            foreach (var l in snap.Listeners)
                curListeners[ListenKey(l)] = l;

            foreach (var (k, l) in curListeners)
            {
                if (!_prevListeners.ContainsKey(k))
                    events.Add(new RecEvent(ts, "listen_start", ProtoName(l.Protocol),
                        l.Address.ToString(), l.Port, null, null, null, l.Pid));
            }
            foreach (var (k, l) in _prevListeners)
            {
                if (!curListeners.ContainsKey(k))
                    events.Add(new RecEvent(ts, "listen_stop", ProtoName(l.Protocol),
                        l.Address.ToString(), l.Port, null, null, null, l.Pid));
            }
            _prevListeners.Clear();
            foreach (var (k, v) in curListeners) _prevListeners[k] = v;
        }
        else
        {
            foreach (var (k, v) in cur) _prev[k] = v;
            foreach (var l in snap.Listeners) _prevListeners[ListenKey(l)] = l;
            IsBaseline = false;
        }

        // 进程：新增或内容变化才写 P 行
        foreach (var (pid, p) in snap.Processes)
        {
            if (!_prevProcs.TryGetValue(pid, out var old) || old != p)
            {
                procs.Add(new RecProcess(pid, p.Name, p.Path, p.CommandLine,
                    p.StartTime?.ToString("o")));
            }
        }
        _prevProcs.Clear();
        foreach (var (k, v) in snap.Processes) _prevProcs[k] = v;

        return new DiffResult(events, procs);
    }

    private static (string, string, int, string, int, int) ConnKey(ConnectionInfo c) =>
        (ProtoName(c.Protocol), c.LocalAddress.ToString(), c.LocalPort,
         c.RemoteAddress?.ToString() ?? "", c.RemotePort ?? 0, c.Pid);

    private static (string, string, int, int) ListenKey(ListenerInfo l) =>
        (ProtoName(l.Protocol), l.Address.ToString(), l.Port, l.Pid);

    private static string ProtoName(Protocol p) => p == Protocol.Tcp ? "tcp" : "udp";
}
