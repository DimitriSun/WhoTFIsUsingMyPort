using System.Net;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>列表页的一行：TCP 连接或 UDP 监听 + 进程信息 + 服务名 + 语义标记。</summary>
public sealed class PortRowViewModel : IEquatable<PortRowViewModel>
{
    private static readonly Dictionary<int, string> KnownPorts = new()
    {
        [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP", [53] = "DNS",
        [80] = "HTTP", [110] = "POP3", [135] = "RPC", [139] = "NetBIOS", [143] = "IMAP",
        [443] = "HTTPS", [445] = "SMB", [1433] = "MSSQL", [1521] = "Oracle",
        [2375] = "Docker", [2376] = "Docker TLS", [3000] = "Dev/Node",
        [3306] = "MySQL", [3389] = "RDP", [4200] = "Angular", [5000] = "HTTP/Flask",
        [5173] = "Vite", [5432] = "PostgreSQL", [5672] = "RabbitMQ", [5900] = "VNC",
        [6379] = "Redis", [7890] = "Proxy", [8000] = "HTTP-Alt", [8080] = "HTTP-Alt",
        [8443] = "HTTPS-Alt", [8888] = "Fiddler/Dev", [9000] = "PHP/MinIO",
        [9090] = "Prometheus", [9200] = "Elasticsearch", [10808] = "SOCKS/Proxy",
        [11434] = "Ollama", [27017] = "MongoDB",
    };

    public PortRowViewModel(ConnectionInfo c, ProcessDetail? p, IReadOnlyList<string> services)
    {
        Protocol = c.Protocol == Core.Model.Protocol.Udp ? "UDP" : "TCP";
        State = c.State;
        LocalAddress = c.LocalAddress.ToString();
        LocalPort = c.LocalPort;
        Local = $"{LocalAddress}:{LocalPort}";
        Remote = c.RemoteAddress is null
            ? "-"
            : $"{c.RemoteAddress}:{c.RemotePort}";
        IsExternal = c.RemoteAddress is not null
            && !IPAddress.IsLoopback(c.RemoteAddress)
            && !c.RemoteAddress.Equals(IPAddress.Any)
            && !c.RemoteAddress.Equals(IPAddress.IPv6Any);
        Pid = c.Pid;
        ProcessName = p?.Name ?? $"PID {c.Pid}";
        ProcessPath = p?.Path ?? "";
        CommandLine = p?.CommandLine ?? "";
        Services = services.Count > 0 ? string.Join(", ", services) : "";
        PortTag = KnownPorts.TryGetValue(LocalPort, out var tag) ? tag : "";
    }

    public PortRowViewModel(ListenerInfo l, ProcessDetail? p, IReadOnlyList<string> services)
    {
        Protocol = l.Protocol == Core.Model.Protocol.Udp ? "UDP" : "TCP";
        State = "LISTEN";
        LocalAddress = l.Address.ToString();
        LocalPort = l.Port;
        Local = $"{LocalAddress}:{LocalPort}";
        Remote = "-";
        IsExternal = false;
        Pid = l.Pid;
        ProcessName = p?.Name ?? $"PID {l.Pid}";
        ProcessPath = p?.Path ?? "";
        CommandLine = p?.CommandLine ?? "";
        Services = services.Count > 0 ? string.Join(", ", services) : "";
        PortTag = KnownPorts.TryGetValue(LocalPort, out var tag) ? tag : "";
    }

    public string Protocol { get; }
    public string State { get; }
    public string LocalAddress { get; }
    public int LocalPort { get; }
    public string Local { get; }
    public string Remote { get; }
    public bool IsExternal { get; }
    public int Pid { get; }
    public string ProcessName { get; }
    public string ProcessPath { get; }
    public string CommandLine { get; }
    public string Services { get; }
    public string PortTag { get; }

    public string PortDisplay => string.IsNullOrEmpty(PortTag) ? LocalPort.ToString() : $"{LocalPort} · {PortTag}";
    public bool IsListening => State == "LISTEN";
    public bool IsEstablished => State == "ESTABLISHED";
    public bool IsWarningState => State is "TIME_WAIT" or "CLOSE_WAIT" or "FIN_WAIT1" or "FIN_WAIT2" or "SYN_SENT";
    public bool IsUdp => Protocol == "UDP";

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
