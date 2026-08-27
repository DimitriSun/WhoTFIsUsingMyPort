using System.Diagnostics;
using System.Management;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>
/// 进程信息提供：PID → 名称/路径/命令行/启动时间。
/// 路径与命令行通过 WMI (Win32_Process) 批量获取；提权运行时覆盖所有进程，
/// 非提权时 SYSTEM 等进程的路径可能不可用（返回 null，UI 显示占位）。
/// </summary>
public sealed class ProcessInfoProvider
{
    public IReadOnlyDictionary<int, ProcessDetail> GetDetails(IEnumerable<int> pids)
    {
        var ids = pids.Distinct().ToList();
        var result = new Dictionary<int, ProcessDetail>(ids.Count);
        if (ids.Count == 0) return result;

        var wmi = QueryWmi();

        foreach (var pid in ids)
        {
            string name;
            string? path = null;
            string? cmd = null;
            DateTime? start = null;

            wmi.TryGetValue(pid, out var w);
            path = w.exe;
            cmd = w.cmd;

            try
            {
                using var p = Process.GetProcessById(pid);
                name = p.ProcessName;
                try { path ??= p.MainModule?.FileName; } catch { }
                try { start = p.StartTime; } catch { }
            }
            catch
            {
                name = $"PID {pid}";
            }

            result[pid] = new ProcessDetail(pid, name, path, cmd, start);
        }
        return result;
    }

    private static Dictionary<int, (string? exe, string? cmd)> QueryWmi()
    {
        var map = new Dictionary<int, (string?, string?)>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\cimv2",
                "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process");
            foreach (var obj in searcher.Get())
            {
                try
                {
                    int pid = Convert.ToInt32(obj["ProcessId"]);
                    map[pid] = (obj["ExecutablePath"] as string, obj["CommandLine"] as string);
                }
                catch { }
            }
        }
        catch
        {
            // WMI 服务不可用（如极简环境）时降级：仅用 Process 类信息
        }
        return map;
    }
}
