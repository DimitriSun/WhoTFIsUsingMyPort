using Whotfisusingmyport.Core.Collectors;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core;

/// <summary>
/// 采集数据源抽象：Windows 一期实现（IP Helper API + WMI），
/// Linux 二期用 /proc/net 或 ss 实现（见 docs/LINUX.md）。
/// </summary>
public interface IPortDataSource
{
    PortSnapshot Capture();
}

/// <summary>一次采集的组织入口：连接表 + 监听表 + 进程详情。</summary>
public sealed class PortCollector : IPortDataSource
{
    private readonly ProcessInfoProvider _processes = new();
    private readonly ServiceMapper _services = new();

    public PortSnapshot Capture()
    {
        var tcp = new List<ConnectionInfo>();
        var udp = new List<ListenerInfo>();

        try { tcp.AddRange(NativeMethods.GetTcpConnections(NativeMethods.AfInet)); } catch { }
        try { tcp.AddRange(NativeMethods.GetTcpConnections(NativeMethods.AfInet6)); } catch { }
        try { udp.AddRange(NativeMethods.GetUdpListeners(NativeMethods.AfInet)); } catch { }
        try { udp.AddRange(NativeMethods.GetUdpListeners(NativeMethods.AfInet6)); } catch { }

        var listeners = tcp.Where(c => c.IsListening)
            .Select(c => new ListenerInfo(Protocol.Tcp, c.LocalAddress, c.LocalPort, c.Pid, c.IsIpv6))
            .ToList();
        listeners.AddRange(udp);

        var pids = tcp.Select(c => c.Pid).Concat(udp.Select(u => u.Pid)).Distinct().ToList();
        var processes = _processes.GetDetails(pids);
        _services.RefreshIfStale();

        return new PortSnapshot
        {
            Connections = tcp,
            Listeners = listeners,
            Processes = processes,
            CapturedAt = DateTime.Now,
        };
    }

    public IReadOnlyList<string> ServicesForPid(int pid) => _services.ForPid(pid);
}
