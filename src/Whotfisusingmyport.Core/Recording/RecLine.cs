namespace Whotfisusingmyport.Core.Recording;

/// <summary>录制文件头（H 行）。</summary>
public sealed record RecHeader(
    string Machine,
    string Os,
    string Tz,
    double IntervalSeconds,
    string StartedAt);

/// <summary>进程信息行（P 行）。</summary>
public sealed record RecProcess(
    int Pid,
    string Name,
    string? Path,
    string? Cmd,
    string? StartedAt);

/// <summary>事件行（E 行）。ty: connect / close / listen_start / listen_stop。</summary>
public sealed record RecEvent(
    string Ts,
    string Ty,
    string Proto,
    string La,
    int Lp,
    string? Ra,
    int? Rp,
    string? State,
    int Pid);

/// <summary>关键帧行（K 行）：完整状态快照，用于时间轴随机跳转定位。</summary>
public sealed record RecKeyframe(
    string Ts,
    IReadOnlyList<RecEvent>? Conns,
    IReadOnlyList<RecKeyListener>? Listeners,
    IReadOnlyList<RecProcess>? Procs);

/// <summary>关键帧里的监听端点。</summary>
public sealed record RecKeyListener(string Proto, string Addr, int Port, int Pid);

/// <summary>一次 diff 的结果：事件 + 进程行。</summary>
public sealed record DiffResult(IReadOnlyList<RecEvent> Events, IReadOnlyList<RecProcess> Processes);
