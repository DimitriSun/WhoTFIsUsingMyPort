using System.Management;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>
/// PID → 服务名 映射（svchost 进程显示具体服务，如 "DNS Client"）。
/// 通过 WMI Win32_Service 批量获取，TTL 缓存 30 秒。
/// </summary>
public sealed class ServiceMapper
{
    private readonly object _gate = new();
    private Dictionary<int, List<string>> _map = new();
    private DateTime _lastRefresh = DateTime.MinValue;
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public void RefreshIfStale()
    {
        lock (_gate)
        {
            if (DateTime.Now - _lastRefresh < Ttl) return;
            _lastRefresh = DateTime.Now;

            try
            {
                var m = new Dictionary<int, List<string>>();
                using var searcher = new ManagementObjectSearcher(
                    "root\\cimv2",
                    "SELECT ProcessId, Name FROM Win32_Service");
                foreach (var obj in searcher.Get())
                {
                    try
                    {
                        var pidObj = obj["ProcessId"];
                        if (pidObj is null || Convert.ToInt32(pidObj) == 0) continue;
                        int pid = Convert.ToInt32(pidObj);
                        string? name = obj["Name"] as string;
                        if (name is null) continue;
                        if (!m.TryGetValue(pid, out var list))
                            m[pid] = list = new List<string>();
                        list.Add(name);
                    }
                    catch { }
                }
                _map = m;
            }
            catch
            {
                // WMI 不可用时保留旧映射
            }
        }
    }

    public IReadOnlyList<string> ForPid(int pid)
    {
        lock (_gate)
        {
            return _map.TryGetValue(pid, out var list) ? list : Array.Empty<string>();
        }
    }
}
