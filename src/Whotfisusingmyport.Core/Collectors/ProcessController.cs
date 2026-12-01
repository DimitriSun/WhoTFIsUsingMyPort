using System.ComponentModel;
using System.Diagnostics;

namespace Whotfisusingmyport.Core.Collectors;

/// <summary>终止进程操作结果。</summary>
public sealed record KillResult(bool Success, string? ErrorMessage = null);

/// <summary>进程安全判定与终止控制。</summary>
public static class ProcessController
{
    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "smss",
        "csrss",
        "wininit",
        "services",
        "lsass",
        "winlogon",
        "fontdrvhost",
        "dwm",
        "Registry",
        "Memory Compression",
    };

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost",
        "explorer",
        "spoolsv",
        "WmiPrvSE",
    };

    public static bool IsCriticalSystemProcess(int pid, string? processName)
    {
        if (pid <= 4) return true;
        var normalized = NormalizeName(processName);
        return normalized is not null && CriticalProcessNames.Contains(normalized);
    }

    public static bool IsProtectedSystemProcess(int pid, string? processName)
    {
        if (IsCriticalSystemProcess(pid, processName)) return true;
        var normalized = NormalizeName(processName);
        return normalized is not null && ProtectedProcessNames.Contains(normalized);
    }

    public static KillResult KillProcess(int pid, bool entireProcessTree = false)
    {
        if (pid <= 4)
            return new KillResult(false, "Cannot terminate kernel/system PID 0 or 4.");

        try
        {
            using var proc = Process.GetProcessById(pid);
            if (proc.HasExited)
                return new KillResult(true);

            proc.Kill(entireProcessTree);
            proc.WaitForExit(3000);
            return new KillResult(true);
        }
        catch (ArgumentException)
        {
            // Process already exited.
            return new KillResult(true);
        }
        catch (Win32Exception ex)
        {
            return new KillResult(false, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return new KillResult(false, ex.Message);
        }
        catch (Exception ex)
        {
            return new KillResult(false, ex.Message);
        }
    }

    private static string? NormalizeName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name;
    }
}
