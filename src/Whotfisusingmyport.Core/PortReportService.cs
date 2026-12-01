using Whotfisusingmyport.Core.Collectors;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core;

/// <summary>端口侦探报告。</summary>
public sealed class PortReport
{
    public required int Port { get; init; }
    public required IReadOnlyList<ListenerInfo> Listeners { get; init; }
    public required IReadOnlyList<ConnectionInfo> Connections { get; init; }
    public required IReadOnlyList<ProcessDetail> RelatedProcesses { get; init; }
    public required IReadOnlyList<string> Services { get; init; }
    public required PortRange? ExcludedRange { get; init; }
    public required bool InTimeWait { get; init; }
    public IReadOnlyList<ExcludedPortEntry> ExcludedEntries { get; init; } = Array.Empty<ExcludedPortEntry>();
}

/// <summary>端口侦探：输入端口号 → 一次说清监听者/进程/服务/保留段/TIME_WAIT。</summary>
public sealed class PortReportService
{
    private readonly PortCollector _collector;
    private readonly ServiceMapper _services;
    private readonly ExcludedPortRangeProvider _ranges = new();

    public PortReportService(PortCollector? collector = null, ServiceMapper? services = null)
    {
        _collector = collector ?? new PortCollector();
        _services = services ?? new ServiceMapper();
    }

    public PortCollector Collector => _collector;
    public ExcludedPortRangeProvider ExcludedRanges => _ranges;

    public PortReport Build(int port)
    {
        return BuildFromSnapshot(_collector.Capture(), port);
    }

    public PortReport BuildFromSnapshot(PortSnapshot snap, int port)
    {
        _services.RefreshIfStale();
        _ranges.RefreshIfStale();

        var listeners = snap.Listeners.Where(l => l.Port == port).ToList();
        var conns = snap.Connections
            .Where(c => c.LocalPort == port || (c.RemotePort == port && c.RemoteAddress != null))
            .ToList();
        var pids = listeners.Select(l => l.Pid)
            .Concat(conns.Select(c => c.Pid))
            .Distinct()
            .ToList();

        var procs = pids
            .Select(pid => snap.Processes.TryGetValue(pid, out var d)
                ? d
                : new ProcessDetail(pid, $"PID {pid}", null, null, null))
            .ToList();

        var svc = pids.SelectMany(p => _services.ForPid(p)).Distinct().ToList();
        var excludedEntries = _ranges.Entries
            .Where(e => port >= e.Start && port <= e.End)
            .ToList();

        return new PortReport
        {
            Port = port,
            Listeners = listeners,
            Connections = conns,
            RelatedProcesses = procs,
            Services = svc,
            ExcludedRange = _ranges.Ranges.FirstOrDefault(r => port >= r.Start && port <= r.End),
            InTimeWait = conns.Any(c => c.State == "TIME_WAIT"),
            ExcludedEntries = excludedEntries,
        };
    }
}
