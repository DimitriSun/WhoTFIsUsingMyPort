using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>列表页的一行：连接 + 进程信息 + 服务名。</summary>
public sealed class PortRowViewModel : IEquatable<PortRowViewModel>
{
    public PortRowViewModel(ConnectionInfo c, ProcessDetail? p, IReadOnlyList<string> services)
    {
        Protocol = c.Protocol.ToString().ToUpperInvariant();
        State = c.State;
        LocalAddress = c.LocalAddress.ToString();
        LocalPort = c.LocalPort;
        Local = $"{LocalAddress}:{LocalPort}";
        Remote = c.RemoteAddress is null
            ? "-"
            : $"{c.RemoteAddress}:{c.RemotePort}";
        Pid = c.Pid;
        ProcessName = p?.Name ?? $"PID {c.Pid}";
        ProcessPath = p?.Path ?? "";
        CommandLine = p?.CommandLine ?? "";
        Services = services.Count > 0 ? string.Join(", ", services) : "";
    }

    public string Protocol { get; }
    public string State { get; }
    public string LocalAddress { get; }
    public int LocalPort { get; }
    public string Local { get; }
    public string Remote { get; }
    public int Pid { get; }
    public string ProcessName { get; }
    public string ProcessPath { get; }
    public string CommandLine { get; }
    public string Services { get; }

    /// <summary>内容相等（用于刷新时复用未变化的行，保持 DataGrid 滚动位置）。</summary>
    public bool Equals(PortRowViewModel? other) =>
        other is not null &&
        Protocol == other.Protocol &&
        State == other.State &&
        Local == other.Local &&
        Remote == other.Remote &&
        Pid == other.Pid &&
        ProcessName == other.ProcessName &&
        ProcessPath == other.ProcessPath &&
        Services == other.Services;

    public override bool Equals(object? obj) => Equals(obj as PortRowViewModel);

    public override int GetHashCode() => HashCode.Combine(Protocol, State, Local, Remote, Pid, ProcessName, ProcessPath, Services);
}
