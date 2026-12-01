using System.Net;

namespace Whotfisusingmyport.Core.Model;

/// <summary>传输层协议。</summary>
public enum Protocol
{
    Tcp,
    Udp,
}

/// <summary>一条 TCP 连接（含监听态）。</summary>
public sealed record ConnectionInfo(
    Protocol Protocol,
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress? RemoteAddress,
    int? RemotePort,
    string State,
    int Pid,
    bool IsIpv6)
{
    public bool IsListening => State == "LISTEN";
}

/// <summary>一个监听端点（TCP LISTEN 或 UDP）。</summary>
public sealed record ListenerInfo(
    Protocol Protocol,
    IPAddress Address,
    int Port,
    int Pid,
    bool IsIpv6);

/// <summary>进程信息。</summary>
public sealed record ProcessDetail(
    int Pid,
    string Name,
    string? Path,
    string? CommandLine,
    DateTime? StartTime,
    int? ParentPid = null);

/// <summary>端口区间（Windows 动态保留段）。</summary>
public sealed record PortRange(int Start, int End);

/// <summary>一次采集快照。</summary>
public sealed class PortSnapshot
{
    public required IReadOnlyList<ConnectionInfo> Connections { get; init; }
    public required IReadOnlyList<ListenerInfo> Listeners { get; init; }
    public required IReadOnlyDictionary<int, ProcessDetail> Processes { get; init; }
    public required DateTime CapturedAt { get; init; }
}
