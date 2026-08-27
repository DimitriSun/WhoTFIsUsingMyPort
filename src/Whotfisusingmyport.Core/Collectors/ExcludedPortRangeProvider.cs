using System.Diagnostics;
using System.Text.RegularExpressions;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>
/// Windows 动态保留端口段（Hyper-V/WSL 常见"端口被神秘占用"的元凶）。
/// 通过 netsh 查询，TTL 缓存 60 秒。
/// </summary>
public sealed class ExcludedPortRangeProvider
{
    private readonly object _gate = new();
    private IReadOnlyList<PortRange> _ranges = Array.Empty<PortRange>();
    private DateTime _lastRefresh = DateTime.MinValue;
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);
    private static readonly Regex Row = new(@"^\*?\s*(\d+)\s+(\d+)\s*$", RegexOptions.Compiled);

    public void RefreshIfStale()
    {
        lock (_gate)
        {
            if (DateTime.Now - _lastRefresh < Ttl) return;
            _lastRefresh = DateTime.Now;

            try
            {
                var psi = new ProcessStartInfo("netsh", "interface ipv4 show excludedportrange protocol=tcp")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var p = Process.Start(psi);
                if (p is null) return;
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);

                var ranges = new List<PortRange>();
                foreach (var line in output.Split('\n'))
                {
                    var m = Row.Match(line.Trim());
                    if (m.Success)
                    {
                        int a = int.Parse(m.Groups[1].Value);
                        int b = int.Parse(m.Groups[2].Value);
                        if (b >= a) ranges.Add(new PortRange(a, b));
                    }
                }
                _ranges = ranges;
            }
            catch
            {
                // netsh 不可用时保留旧数据
            }
        }
    }

    public IReadOnlyList<PortRange> Ranges
    {
        get { lock (_gate) { return _ranges; } }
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
}
