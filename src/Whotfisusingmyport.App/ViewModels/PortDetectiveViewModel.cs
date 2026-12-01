using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Whotfisusingmyport.App.Services;
using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.App.ViewModels;

public sealed class DetectiveProcessItem
{
    public required int Pid { get; init; }
    public required string Name { get; init; }
    public required string Path { get; init; }
    public required string CommandLine { get; init; }
    public required string StartedText { get; init; }
    public required string Services { get; init; }
    public string ParentChain { get; init; } = "";
    public bool HasParentChain => !string.IsNullOrEmpty(ParentChain);
    public bool HasPath => !string.IsNullOrEmpty(Path);
    public bool CanKill => Pid > 4;
}

public sealed class DetectiveListenerItem
{
    public required string Protocol { get; init; }
    public required string Endpoint { get; init; }
    public required int Pid { get; init; }
    public required string IpVersion { get; init; }
}

public sealed class DetectiveConnItem
{
    public required string Protocol { get; init; }
    public required string State { get; init; }
    public required string Local { get; init; }
    public required string Remote { get; init; }
    public required int Pid { get; init; }
}

public sealed class DetectiveBatchItem
{
    public required int Port { get; init; }
    public required string PortDisplay { get; init; }
    public required string StatusText { get; init; }
    public required string StatusTone { get; init; } // "free" | "busy" | "reserved" | "timewait"
    public bool IsFree => StatusTone == "free";
    public bool IsBusy => StatusTone == "busy";
    public bool IsWarn => StatusTone is "reserved" or "timewait";
    public required string Protocols { get; init; }
    public required string OwnerDisplay { get; init; }
    public required string DetailText { get; init; }
    public int? PrimaryPid { get; init; }
    public string PrimaryProcessName { get; init; } = "";
    public string PrimaryProcessPath { get; init; } = "";
    public bool CanKill => PrimaryPid is > 4;
}

/// <summary>端口侦探：单端口深度诊断（含父进程链）+ 端口段/多端口批量体检。</summary>
public sealed class PortDetectiveViewModel : ObservableObject, IDisposable
{
    private const int MaxBatchPorts = 256;
    private const string DevPortsPreset = "80,443,3000,3306,5000,5173,5432,6379,8000,8080,8443,9000,11434,27017";

    private static readonly Regex DashSpacingRegex = new(@"\s*-\s*", RegexOptions.Compiled);
    private static readonly char[] TokenSeparators = [',', ';', '，', '；', ' ', '\t', '\r', '\n'];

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

    private readonly LiveMonitorService? _monitor;
    private readonly PortReportService _service;
    private string _portInput = "";
    private string _verdictTitle = "";
    private string _verdictSub = "";
    private string _verdictTone = "idle"; // idle | free | busy | warn | error
    private string _excludedWarning = "";
    private string _timeWaitNotice = "";
    private bool _hasResult;
    private bool _isSingleMode;
    private bool _isBatchMode;
    private bool _busy;
    private readonly Action _langHandler;

    public ObservableCollection<DetectiveListenerItem> Listeners { get; } = new();
    public ObservableCollection<DetectiveProcessItem> Processes { get; } = new();
    public ObservableCollection<DetectiveConnItem> Connections { get; } = new();
    public ObservableCollection<DetectiveBatchItem> BatchItems { get; } = new();

    public PortDetectiveViewModel(LiveMonitorService? monitor = null, int? initialPort = null)
    {
        _monitor = monitor;
        _service = monitor is not null
            ? new PortReportService(monitor.Collector)
            : new PortReportService();

        _verdictTitle = Localization.Instance.Get("detective_title");
        _verdictSub = Localization.Instance.Get("detective_hint");
        QueryCommand = new RelayCommand(async () => await QueryAsync());
        DevPortsCheckCommand = new RelayCommand(async () => await QueryInputAsync(DevPortsPreset));

        _langHandler = () =>
        {
            if (!_hasResult && _verdictTone == "idle")
            {
                VerdictTitle = T("detective_title");
                VerdictSub = T("detective_hint");
            }
            OnPropertyChanged(nameof(ListenersHeader));
            OnPropertyChanged(nameof(ConnectionsHeader));
        };
        Localization.Instance.LanguageChanged += _langHandler;

        if (initialPort is { } p)
        {
            _portInput = p.ToString();
            _ = QueryAsync();
        }
    }

    public string PortInput { get => _portInput; set => Set(ref _portInput, value); }
    public string VerdictTitle { get => _verdictTitle; private set => Set(ref _verdictTitle, value); }
    public string VerdictSub { get => _verdictSub; private set => Set(ref _verdictSub, value); }
    public string VerdictTone { get => _verdictTone; private set => Set(ref _verdictTone, value); }
    public bool IsIdleTone => _verdictTone == "idle";
    public bool IsBusyTone => _verdictTone is "busy" or "error";
    public bool IsWarnTone => _verdictTone == "warn";
    public bool IsFreeTone => _verdictTone == "free";

    public string ExcludedWarning
    {
        get => _excludedWarning;
        private set { if (Set(ref _excludedWarning, value)) OnPropertyChanged(nameof(HasExcludedWarning)); }
    }
    public bool HasExcludedWarning => !string.IsNullOrEmpty(_excludedWarning);

    public string TimeWaitNotice
    {
        get => _timeWaitNotice;
        private set { if (Set(ref _timeWaitNotice, value)) OnPropertyChanged(nameof(HasTimeWaitNotice)); }
    }
    public bool HasTimeWaitNotice => !string.IsNullOrEmpty(_timeWaitNotice);

    public bool HasResult { get => _hasResult; private set => Set(ref _hasResult, value); }
    public bool IsSingleMode { get => _isSingleMode; private set => Set(ref _isSingleMode, value); }
    public bool IsBatchMode { get => _isBatchMode; private set => Set(ref _isBatchMode, value); }
    public bool HasNoListeners => IsSingleMode && Listeners.Count == 0;
    public string ListenersHeader => string.Format(T("detective_listeners"), Listeners.Count);
    public string ConnectionsHeader => string.Format(T("detective_conns"), Connections.Count);

    public RelayCommand QueryCommand { get; }
    public RelayCommand DevPortsCheckCommand { get; }

    private string T(string key) => Localization.Instance.Get(key);

    public Task InspectPortAsync(int port)
    {
        PortInput = port.ToString();
        return QueryAsync();
    }

    public Task QueryInputAsync(string input)
    {
        PortInput = input;
        return QueryAsync();
    }

    public async Task QueryAsync()
    {
        if (_busy) return;

        if (!TryParsePorts(PortInput, out var ports, out bool exceededLimit))
        {
            VerdictTitle = exceededLimit ? T("detective_range_limit") : T("detective_invalid");
            VerdictSub = T("detective_hint");
            ExcludedWarning = "";
            TimeWaitNotice = "";
            SetTone("error");
            HasResult = false;
            IsSingleMode = false;
            IsBatchMode = false;
            return;
        }

        _busy = true;
        try
        {
            if (ports.Count == 1)
                await RunSinglePortAsync(ports[0]);
            else
                await RunBatchPortsAsync(ports);
        }
        catch (Exception ex)
        {
            VerdictTitle = string.Format(T("detective_failed"), ex.Message);
            ExcludedWarning = "";
            TimeWaitNotice = "";
            SetTone("error");
            HasResult = false;
            IsSingleMode = false;
            IsBatchMode = false;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RunSinglePortAsync(int port)
    {
        var (r, parentChains) = await Task.Run(() =>
        {
            var snap = _service.Collector.Capture();
            _service.ExcludedRanges.RefreshIfStale();
            var report = _service.BuildFromSnapshot(snap, port);

            var chains = new Dictionary<int, string>(report.RelatedProcesses.Count);
            foreach (var p in report.RelatedProcesses)
            {
                var raw = ResolveParentChain(snap, p.Pid);
                if (!string.IsNullOrEmpty(raw))
                    chains[p.Pid] = raw;
            }
            return (report, chains);
        });

        BatchItems.Clear();

        Listeners.Clear();
        foreach (var l in r.Listeners)
        {
            Listeners.Add(new DetectiveListenerItem
            {
                Protocol = l.Protocol.ToString().ToUpperInvariant(),
                Endpoint = $"{l.Address}:{l.Port}",
                Pid = l.Pid,
                IpVersion = l.IsIpv6 ? "IPv6" : "IPv4",
            });
        }

        Processes.Clear();
        foreach (var p in r.RelatedProcesses)
        {
            var svcs = _monitor is not null ? _monitor.ServicesForPid(p.Pid) : r.Services;
            var parentChain = parentChains.TryGetValue(p.Pid, out var rawChain)
                ? string.Format(T("detective_parent_chain"), rawChain)
                : "";

            Processes.Add(new DetectiveProcessItem
            {
                Pid = p.Pid,
                Name = p.Name,
                Path = p.Path ?? "",
                CommandLine = p.CommandLine ?? "",
                StartedText = p.StartTime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-",
                Services = svcs.Count > 0 ? string.Join(", ", svcs) : "",
                ParentChain = parentChain,
            });
        }

        Connections.Clear();
        foreach (var c in r.Connections.Take(100))
        {
            Connections.Add(new DetectiveConnItem
            {
                Protocol = c.Protocol.ToString().ToUpperInvariant(),
                State = c.State,
                Local = $"{c.LocalAddress}:{c.LocalPort}",
                Remote = c.RemoteAddress is null ? "-" : $"{c.RemoteAddress}:{c.RemotePort}",
                Pid = c.Pid,
            });
        }

        ExcludedWarning = r.ExcludedRange is { } range
            ? string.Format(T("detective_excluded"), range.Start, range.End)
            : "";
        TimeWaitNotice = r.InTimeWait ? T("detective_timewait") : "";

        if (r.Listeners.Count > 0)
        {
            VerdictTitle = T("detective_verdict_busy");
            SetTone("busy");
        }
        else if (r.ExcludedRange is not null)
        {
            VerdictTitle = T("detective_verdict_reserved");
            SetTone("warn");
        }
        else if (r.InTimeWait)
        {
            VerdictTitle = T("detective_verdict_timewait");
            SetTone("warn");
        }
        else
        {
            VerdictTitle = T("detective_verdict_free");
            SetTone("free");
        }

        VerdictSub = string.Format(T("detective_report"), FormatPortDisplay(port), DateTime.Now.ToString("HH:mm:ss"));
        HasResult = true;
        IsBatchMode = false;
        IsSingleMode = true;
        OnPropertyChanged(nameof(HasNoListeners));
        OnPropertyChanged(nameof(ListenersHeader));
        OnPropertyChanged(nameof(ConnectionsHeader));
    }

    private async Task RunBatchPortsAsync(List<int> ports)
    {
        var statusFree = T("detective_status_free");
        var statusBusy = T("detective_status_busy");
        var statusReserved = T("detective_status_reserved");
        var statusTimeWait = T("detective_status_timewait");
        var excludedFmt = T("detective_excluded");
        var timeWaitNotice = T("detective_timewait");
        var connsFmt = T("detective_conns");

        var (items, freeCount, busyCount, reservedCount, timeWaitCount) = await Task.Run(() =>
        {
            var snap = _service.Collector.Capture();
            _service.ExcludedRanges.RefreshIfStale();

            var list = new List<DetectiveBatchItem>(ports.Count);
            int free = 0, busy = 0, reserved = 0, tw = 0;

            foreach (int port in ports)
            {
                var r = _service.BuildFromSnapshot(snap, port);

                string protocols = ResolveProtocolsText(r);

                if (r.Listeners.Count > 0)
                {
                    busy++;
                    var distinctPids = r.Listeners.Select(l => l.Pid).Distinct().ToList();
                    int firstPid = distinctPids[0];
                    var proc = r.RelatedProcesses.FirstOrDefault(p => p.Pid == firstPid)
                        ?? (snap.Processes.TryGetValue(firstPid, out var sp) ? sp : null);
                    string procName = proc?.Name ?? $"PID {firstPid}";
                    string procPath = proc?.Path ?? "";

                    string owner = distinctPids.Count > 1
                        ? $"{procName} (PID {firstPid}) +{distinctPids.Count - 1}"
                        : $"{procName} (PID {firstPid})";

                    var endpoints = r.Listeners
                        .Select(l => $"{l.Address}:{l.Port}")
                        .Distinct()
                        .Take(3)
                        .ToList();
                    var svcs = _monitor is not null ? _monitor.ServicesForPid(firstPid) : r.Services;
                    string detail = string.Join(", ", endpoints);
                    if (svcs.Count > 0)
                        detail = $"{detail} · {string.Join(", ", svcs)}";

                    list.Add(new DetectiveBatchItem
                    {
                        Port = port,
                        PortDisplay = FormatPortDisplay(port),
                        StatusText = statusBusy,
                        StatusTone = "busy",
                        Protocols = protocols,
                        OwnerDisplay = owner,
                        DetailText = detail,
                        PrimaryPid = firstPid,
                        PrimaryProcessName = procName,
                        PrimaryProcessPath = procPath,
                    });
                }
                else if (r.ExcludedRange is { } range)
                {
                    reserved++;
                    list.Add(new DetectiveBatchItem
                    {
                        Port = port,
                        PortDisplay = FormatPortDisplay(port),
                        StatusText = statusReserved,
                        StatusTone = "reserved",
                        Protocols = protocols,
                        OwnerDisplay = $"Reserved {range.Start}-{range.End}",
                        DetailText = string.Format(excludedFmt, range.Start, range.End),
                    });
                }
                else if (r.InTimeWait)
                {
                    tw++;
                    var twProc = r.RelatedProcesses.FirstOrDefault(p => p.Pid > 0);
                    string owner = twProc is not null ? $"{twProc.Name} (PID {twProc.Pid})" : "TIME_WAIT";
                    int twCount = r.Connections.Count(c => c.State == "TIME_WAIT");
                    list.Add(new DetectiveBatchItem
                    {
                        Port = port,
                        PortDisplay = FormatPortDisplay(port),
                        StatusText = statusTimeWait,
                        StatusTone = "timewait",
                        Protocols = protocols,
                        OwnerDisplay = owner,
                        DetailText = $"{twCount}× TIME_WAIT · {timeWaitNotice}",
                        PrimaryPid = twProc?.Pid,
                        PrimaryProcessName = twProc?.Name ?? "",
                        PrimaryProcessPath = twProc?.Path ?? "",
                    });
                }
                else
                {
                    free++;
                    list.Add(new DetectiveBatchItem
                    {
                        Port = port,
                        PortDisplay = FormatPortDisplay(port),
                        StatusText = statusFree,
                        StatusTone = "free",
                        Protocols = protocols,
                        OwnerDisplay = "-",
                        DetailText = r.Connections.Count > 0 ? string.Format(connsFmt, r.Connections.Count) : "-",
                    });
                }
            }

            return (list, free, busy, reserved, tw);
        });

        Listeners.Clear();
        Processes.Clear();
        Connections.Clear();
        ExcludedWarning = "";
        TimeWaitNotice = "";

        BatchItems.Clear();
        foreach (var item in items)
            BatchItems.Add(item);

        VerdictTitle = string.Format(
            T("detective_range_summary"),
            ports.Count,
            freeCount,
            busyCount,
            reservedCount,
            timeWaitCount);
        VerdictSub = $"{DateTime.Now:HH:mm:ss} · {T("detective_click_row_hint")}";

        if (busyCount > 0) SetTone("busy");
        else if (reservedCount > 0 || timeWaitCount > 0) SetTone("warn");
        else SetTone("free");

        HasResult = true;
        IsSingleMode = false;
        IsBatchMode = true;
        OnPropertyChanged(nameof(HasNoListeners));
    }

    private static string ResolveProtocolsText(PortReport r)
    {
        IEnumerable<string> protos = r.Listeners.Select(l => l.Protocol.ToString().ToUpperInvariant());
        var list = protos.Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (list.Count == 0 && r.Connections.Count > 0)
        {
            list = r.Connections
                .Select(c => c.Protocol.ToString().ToUpperInvariant())
                .Distinct()
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }
        if (list.Count == 0 && r.ExcludedEntries.Count > 0)
        {
            list = r.ExcludedEntries
                .Select(e => e.Protocol.ToUpperInvariant())
                .Distinct()
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }
        return list.Count > 0 ? string.Join(", ", list) : "-";
    }

    private static string ResolveParentChain(PortSnapshot snap, int pid)
    {
        if (!snap.Processes.TryGetValue(pid, out var current))
            return "";
        if (current.ParentPid is not { } nextPid || nextPid <= 0 || nextPid == pid)
            return "";

        var chain = new List<string>(8) { $"{current.Name} ({current.Pid})" };
        var visited = new HashSet<int> { pid };

        for (int hop = 0; hop < 6 && nextPid > 0; hop++)
        {
            if (!visited.Add(nextPid))
                break;

            if (snap.Processes.TryGetValue(nextPid, out var parent))
            {
                chain.Add($"{parent.Name} ({parent.Pid})");
                nextPid = parent.ParentPid ?? 0;
            }
            else
            {
                string? fallbackName = TryGetLiveProcessName(nextPid);
                chain.Add(!string.IsNullOrEmpty(fallbackName)
                    ? $"{fallbackName} ({nextPid})"
                    : $"PID {nextPid}");
                break;
            }
        }

        if (chain.Count <= 1)
            return "";

        chain.Reverse();
        return string.Join(" → ", chain);
    }

    private static string? TryGetLiveProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParsePorts(string? raw, out List<int> ports, out bool exceededLimit)
    {
        ports = new List<int>();
        exceededLimit = false;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string normalized = DashSpacingRegex.Replace(raw.Trim(), "-");
        var tokens = normalized.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return false;

        var seen = new HashSet<int>();
        foreach (var rawToken in tokens)
        {
            string token = rawToken.TrimStart(':');
            if (string.IsNullOrEmpty(token))
                return false;

            int dashIdx = token.IndexOf('-');
            if (dashIdx >= 0)
            {
                if (token.IndexOf('-', dashIdx + 1) >= 0)
                    return false;

                string startStr = token[..dashIdx].TrimStart(':');
                string endStr = token[(dashIdx + 1)..].TrimStart(':');
                if (!int.TryParse(startStr, out int start) || !int.TryParse(endStr, out int end))
                    return false;
                if (start < 0 || start > 65535 || end < 0 || end > 65535 || start > end)
                    return false;

                for (int p = start; p <= end; p++)
                {
                    if (seen.Add(p))
                    {
                        ports.Add(p);
                        if (ports.Count > MaxBatchPorts)
                        {
                            exceededLimit = true;
                            return false;
                        }
                    }
                }
            }
            else
            {
                if (!int.TryParse(token, out int port) || port < 0 || port > 65535)
                    return false;

                if (seen.Add(port))
                {
                    ports.Add(port);
                    if (ports.Count > MaxBatchPorts)
                    {
                        exceededLimit = true;
                        return false;
                    }
                }
            }
        }

        return ports.Count > 0;
    }

    private static string FormatPortDisplay(int port) =>
        KnownPorts.TryGetValue(port, out var tag) ? $"{port} · {tag}" : port.ToString();

    private void SetTone(string tone)
    {
        VerdictTone = tone;
        OnPropertyChanged(nameof(IsIdleTone));
        OnPropertyChanged(nameof(IsBusyTone));
        OnPropertyChanged(nameof(IsWarnTone));
        OnPropertyChanged(nameof(IsFreeTone));
    }

    public void Dispose()
    {
        Localization.Instance.LanguageChanged -= _langHandler;
    }
}
