using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>
/// 进程信息提供：PID → 名称/路径/命令行/启动时间/父进程 PID。
/// 采用线程安全 PID 缓存 + Win32 QueryFullProcessImageNameW 快速路径 +
/// 仅对新出现 PID 批量分块查询 WMI，消除每秒全量 WMI 扫描的 CPU 开销。
/// </summary>
public sealed class ProcessInfoProvider
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;
    private const int WmiBatchSize = 32;
    private const int ColdStartFullScanThreshold = 20;

    private static readonly TimeSpan ValidationWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EvictionTtl = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly Dictionary<int, CachedEntry> _cache = new();

    private sealed class CachedEntry
    {
        public CachedEntry(ProcessDetail detail, DateTime? startTime, DateTime cachedAt)
        {
            Detail = detail;
            StartTime = startTime;
            CachedAt = cachedAt;
            LastSeen = cachedAt;
            LastValidated = cachedAt;
        }

        public ProcessDetail Detail { get; }
        public DateTime? StartTime { get; }
        public DateTime CachedAt { get; }
        public DateTime LastSeen { get; set; }
        public DateTime LastValidated { get; set; }
    }

    public IReadOnlyDictionary<int, ProcessDetail> GetDetails(IEnumerable<int> pids)
    {
        var ids = pids.Distinct().ToList();
        var result = new Dictionary<int, ProcessDetail>(ids.Count);
        if (ids.Count == 0) return result;

        var now = DateTime.UtcNow;
        var toValidate = new List<(int Pid, CachedEntry Entry)>();
        var missing = new List<int>();
        bool isColdStart;

        lock (_gate)
        {
            EvictStaleLocked(now);
            isColdStart = _cache.Count == 0;

            foreach (var pid in ids)
            {
                if (_cache.TryGetValue(pid, out var entry))
                {
                    entry.LastSeen = now;
                    if (now - entry.LastValidated < ValidationWindow)
                    {
                        result[pid] = entry.Detail;
                    }
                    else
                    {
                        toValidate.Add((pid, entry));
                    }
                }
                else
                {
                    missing.Add(pid);
                }
            }
        }

        var validatedPids = new List<int>();
        var exitedPids = new List<int>();

        foreach (var (pid, entry) in toValidate)
        {
            var status = ValidateCachedProcess(pid, entry);
            switch (status)
            {
                case ValidationStatus.Valid:
                    result[pid] = entry.Detail;
                    validatedPids.Add(pid);
                    break;
                case ValidationStatus.Exited:
                    // Keep last-known detail for this snapshot, but remove from cache to avoid stale data on PID reuse.
                    result[pid] = entry.Detail;
                    exitedPids.Add(pid);
                    break;
                case ValidationStatus.Reused:
                    missing.Add(pid);
                    break;
            }
        }

        var newlyResolved = new Dictionary<int, (ProcessDetail Detail, DateTime? StartTime)>();
        if (missing.Count > 0)
        {
            var wmi = QueryWmiForPids(missing, isColdStart);
            foreach (var pid in missing)
            {
                var (detail, start) = ResolveProcess(pid, wmi);
                result[pid] = detail;
                newlyResolved[pid] = (detail, start);
            }
        }

        lock (_gate)
        {
            foreach (var pid in validatedPids)
            {
                if (_cache.TryGetValue(pid, out var entry))
                {
                    entry.LastValidated = now;
                    entry.LastSeen = now;
                }
            }

            foreach (var pid in exitedPids)
            {
                _cache.Remove(pid);
            }

            foreach (var (pid, (detail, start)) in newlyResolved)
            {
                _cache[pid] = new CachedEntry(detail, start, now);
            }
        }

        return result;
    }

    private enum ValidationStatus
    {
        Valid,
        Exited,
        Reused,
    }

    private static ValidationStatus ValidateCachedProcess(int pid, CachedEntry entry)
    {
        if (pid <= 4) return ValidationStatus.Valid;

        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return ValidationStatus.Exited;

            try
            {
                var startTime = p.StartTime;
                if (entry.StartTime.HasValue && startTime != entry.StartTime.Value)
                    return ValidationStatus.Reused;
            }
            catch
            {
                // Access denied reading StartTime on protected process; fall back to ProcessName check.
            }

            if (!entry.Detail.Name.StartsWith("PID ", StringComparison.Ordinal) &&
                !string.Equals(p.ProcessName, entry.Detail.Name, StringComparison.OrdinalIgnoreCase))
            {
                return ValidationStatus.Reused;
            }

            return ValidationStatus.Valid;
        }
        catch (ArgumentException)
        {
            return ValidationStatus.Exited;
        }
        catch
        {
            return ValidationStatus.Valid;
        }
    }

    private static (ProcessDetail Detail, DateTime? StartTime) ResolveProcess(
        int pid,
        Dictionary<int, (string? Exe, string? Cmd, int? ParentPid)> wmi)
    {
        wmi.TryGetValue(pid, out var w);

        string? path = TryGetImagePath(pid) ?? w.Exe;
        string? cmd = w.Cmd;
        int? parentPid = w.ParentPid;
        DateTime? start = null;
        string name;

        try
        {
            using var p = Process.GetProcessById(pid);
            name = p.ProcessName;
            if (path is null)
            {
                try { path = p.MainModule?.FileName; } catch { }
            }
            try { start = p.StartTime; } catch { }
        }
        catch
        {
            name = pid switch
            {
                0 => "Idle",
                4 => "System",
                _ => !string.IsNullOrEmpty(path)
                    ? Path.GetFileNameWithoutExtension(path)
                    : $"PID {pid}",
            };
        }

        var detail = new ProcessDetail(pid, name, path, cmd, start, parentPid);
        return (detail, start);
    }

    private void EvictStaleLocked(DateTime now)
    {
        if (_cache.Count == 0) return;

        List<int>? stale = null;
        foreach (var (pid, entry) in _cache)
        {
            if (now - entry.LastSeen > EvictionTtl)
            {
                stale ??= new List<int>();
                stale.Add(pid);
            }
        }

        if (stale is not null)
        {
            foreach (var pid in stale)
                _cache.Remove(pid);
        }
    }

    private static Dictionary<int, (string? Exe, string? Cmd, int? ParentPid)> QueryWmiForPids(
        List<int> missing,
        bool isColdStart)
    {
        var map = new Dictionary<int, (string?, string?, int?)>();
        var queryPids = missing.Where(p => p > 0).ToList();
        if (queryPids.Count == 0) return map;

        if (isColdStart && queryPids.Count > ColdStartFullScanThreshold)
        {
            ExecuteWmiQuery(
                "SELECT ProcessId, ExecutablePath, CommandLine, ParentProcessId FROM Win32_Process",
                map);
            return map;
        }

        for (int i = 0; i < queryPids.Count; i += WmiBatchSize)
        {
            int count = Math.Min(WmiBatchSize, queryPids.Count - i);
            var where = string.Join(" OR ", queryPids.GetRange(i, count).Select(p => $"ProcessId = {p}"));
            var query = $"SELECT ProcessId, ExecutablePath, CommandLine, ParentProcessId FROM Win32_Process WHERE {where}";
            ExecuteWmiQuery(query, map);
        }

        return map;
    }

    private static void ExecuteWmiQuery(
        string query,
        Dictionary<int, (string? Exe, string? Cmd, int? ParentPid)> map)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\cimv2", query);
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    try
                    {
                        var pidObj = obj["ProcessId"];
                        if (pidObj is null) continue;
                        int pid = Convert.ToInt32(pidObj);
                        var exe = obj["ExecutablePath"] as string;
                        var cmd = obj["CommandLine"] as string;
                        var parentObj = obj["ParentProcessId"];
                        int? parentPid = parentObj is not null ? Convert.ToInt32(parentObj) : null;
                        map[pid] = (exe, cmd, parentPid);
                    }
                    catch { }
                }
            }
        }
        catch
        {
            // WMI 不可用（如极简环境）时降级：仅用 Win32 / Process 类信息
        }
    }

    private static string? TryGetImagePath(int pid)
    {
        if (pid <= 4) return null;

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero) return null;

            uint size = 1024;
            var buffer = new char[size];
            if (QueryFullProcessImageName(handle, 0, buffer, ref size) && size > 0)
                return new string(buffer, 0, (int)size);

            if (Marshal.GetLastWin32Error() == ErrorInsufficientBuffer)
            {
                size = 4096;
                buffer = new char[size];
                if (QueryFullProcessImageName(handle, 0, buffer, ref size) && size > 0)
                    return new string(buffer, 0, (int)size);
            }

            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                try { CloseHandle(handle); } catch { }
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        IntPtr hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
