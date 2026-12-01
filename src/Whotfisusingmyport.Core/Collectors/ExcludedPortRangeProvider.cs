using System.Diagnostics;
using System.Text.RegularExpressions;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>单条动态保留端口段明细（区分协议与 IPv4/IPv6）。</summary>
public sealed record ExcludedPortEntry(string Protocol, bool IsIpv6, int Start, int End);

/// <summary>
/// Windows 动态保留端口段（Hyper-V/WSL 常见"端口被神秘占用"的元凶）。
/// 通过 netsh 查询 IPv4/IPv6 TCP/UDP，合并去重后 TTL 缓存 60 秒。
/// </summary>
public sealed class ExcludedPortRangeProvider
{
    private readonly object _gate = new();
    private IReadOnlyList<PortRange> _ranges = Array.Empty<PortRange>();
    private IReadOnlyList<ExcludedPortEntry> _entries = Array.Empty<ExcludedPortEntry>();
    private DateTime _lastRefresh = DateTime.MinValue;
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);
    private static readonly Regex Row = new(@"^\*?\s*(\d+)\s+(\d+)\s*$", RegexOptions.Compiled);

    private static readonly (string Protocol, bool IsIpv6, string Args)[] Queries =
    [
        ("tcp", false, "interface ipv4 show excludedportrange protocol=tcp"),
        ("udp", false, "interface ipv4 show excludedportrange protocol=udp"),
        ("tcp", true,  "interface ipv6 show excludedportrange protocol=tcp"),
        ("udp", true,  "interface ipv6 show excludedportrange protocol=udp"),
    ];

    public void RefreshIfStale()
    {
        lock (_gate)
        {
            if (DateTime.Now - _lastRefresh < Ttl) return;
            _lastRefresh = DateTime.Now;

            var tasks = Queries.Select(q => Task.Run(() => QueryNetsh(q.Protocol, q.IsIpv6, q.Args))).ToArray();
            try { Task.WaitAll(tasks); } catch { }

            var allEntries = new List<ExcludedPortEntry>();
            bool anySucceeded = false;

            foreach (var task in tasks)
            {
                if (task.IsCompletedSuccessfully && task.Result.Succeeded)
                {
                    anySucceeded = true;
                    allEntries.AddRange(task.Result.Entries);
                }
            }

            if (!anySucceeded) return;

            var dedupEntries = allEntries
                .Distinct()
                .OrderBy(e => e.Start)
                .ThenBy(e => e.End)
                .ThenBy(e => e.IsIpv6)
                .ThenBy(e => e.Protocol, StringComparer.Ordinal)
                .ToList();

            _entries = dedupEntries;
            _ranges = MergeRanges(dedupEntries);
        }
    }

    public IReadOnlyList<PortRange> Ranges
    {
        get { lock (_gate) { return _ranges; } }
    }

    public IReadOnlyList<ExcludedPortEntry> Entries
    {
        get { lock (_gate) { return _entries; } }
    }

    public bool Contains(int port)
    {
        lock (_gate)
        {
            foreach (var r in _ranges)
                if (port >= r.Start && port <= r.End) return true;
            return false;
        }
    }

    private static (bool Succeeded, List<ExcludedPortEntry> Entries) QueryNetsh(string protocol, bool isIpv6, string args)
    {
        var entries = new List<ExcludedPortEntry>();
        try
        {
            var psi = new ProcessStartInfo("netsh", args)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return (false, entries);

            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);

            foreach (var line in output.Split('\n'))
            {
                var m = Row.Match(line.Trim());
                if (m.Success)
                {
                    int a = int.Parse(m.Groups[1].Value);
                    int b = int.Parse(m.Groups[2].Value);
                    if (b >= a)
                        entries.Add(new ExcludedPortEntry(protocol, isIpv6, a, b));
                }
            }

            return (true, entries);
        }
        catch
        {
            return (false, entries);
        }
    }

    private static List<PortRange> MergeRanges(List<ExcludedPortEntry> entries)
    {
        var merged = new List<PortRange>();
        if (entries.Count == 0) return merged;

        int curStart = entries[0].Start;
        int curEnd = entries[0].End;

        for (int i = 1; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.Start <= curEnd)
            {
                if (e.End > curEnd) curEnd = e.End;
            }
            else
            {
                merged.Add(new PortRange(curStart, curEnd));
                curStart = e.Start;
                curEnd = e.End;
            }
        }

        merged.Add(new PortRange(curStart, curEnd));
        return merged;
    }
}
