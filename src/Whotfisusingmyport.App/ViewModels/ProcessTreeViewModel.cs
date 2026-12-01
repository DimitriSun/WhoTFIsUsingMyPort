using System.Collections.ObjectModel;
using System.Net;
using Avalonia;
using Whotfisusingmyport.Core.Model;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>扁平化的可见进程树行，直接绑定 Avalonia DataGrid（无需额外 TreeDataGrid 依赖）。</summary>
public sealed class ProcessTreeNodeRow : ObservableObject
{
    public int Pid { get; init; }
    public int? ParentPid { get; init; }
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string CommandLine { get; init; } = "";
    public string Services { get; init; } = "";
    public int Depth { get; init; }
    public Thickness IndentPadding => new(10 + Depth * 20, 0, 6, 0);
    public bool HasChildren { get; init; }
    public bool IsExpanded { get; init; }
    public string Chevron => !HasChildren ? " " : (IsExpanded ? "▾" : "▸");
    public int ListeningCount { get; init; }
    public int ConnectionCount { get; init; }
    public int ExternalCount { get; init; }
    public string ListeningPortsText { get; init; } = "";
    public int? FirstListeningPort { get; init; }
    public bool HasListening => ListeningCount > 0;
    public bool HasExternal => ExternalCount > 0;
    public bool IsAncestorOnly { get; init; }

    public bool IsActiveNonListening => !IsAncestorOnly && !HasListening;
    public bool HasPath => !string.IsNullOrEmpty(Path);
    public bool CanKill => Pid > 4;
    public string PidDisplay => $"PID {Pid}";
    public string ListeningDisplay => string.IsNullOrEmpty(ListeningPortsText) ? "-" : ListeningPortsText;
    public string ConnectionCountText => ConnectionCount > 0 ? ConnectionCount.ToString() : "-";
    public string ExternalCountText => ExternalCount > 0 ? ExternalCount.ToString() : "-";

    internal bool ContentEquals(ProcessTreeNodeRow other) =>
        Pid == other.Pid &&
        ParentPid == other.ParentPid &&
        Name == other.Name &&
        Path == other.Path &&
        CommandLine == other.CommandLine &&
        Services == other.Services &&
        Depth == other.Depth &&
        HasChildren == other.HasChildren &&
        IsExpanded == other.IsExpanded &&
        ListeningCount == other.ListeningCount &&
        ConnectionCount == other.ConnectionCount &&
        ExternalCount == other.ExternalCount &&
        ListeningPortsText == other.ListeningPortsText &&
        FirstListeningPort == other.FirstListeningPort &&
        IsAncestorOnly == other.IsAncestorOnly;
}

/// <summary>进程父子层级树 ViewModel：按 PID 聚合监听端口/连接/外网数，并保留用户展开折叠状态。</summary>
public sealed class ProcessTreeViewModel : ObservableObject
{
    private const int MaxDisplayPorts = 8;
    private const int MaxAncestorHops = 16;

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

    private sealed class PidStats
    {
        public int ConnectionCount;
        public int ExternalCount;
        public readonly HashSet<(Protocol Protocol, int Port)> ListeningPorts = new();
    }

    private sealed class TreeNode
    {
        public required int Pid { get; init; }
        public int? ParentPid { get; init; }
        public required string Name { get; init; }
        public required string Path { get; init; }
        public required string CommandLine { get; init; }
        public required string Services { get; init; }
        public int ListeningCount { get; init; }
        public int ConnectionCount { get; init; }
        public int ExternalCount { get; init; }
        public required string ListeningPortsText { get; init; }
        public int? FirstListeningPort { get; init; }
        public bool IsAncestorOnly { get; init; }
        public TreeNode? Parent { get; set; }
        public List<TreeNode> Children { get; } = new();
        public int SubtreeActivity { get; set; }
    }

    private readonly HashSet<int> _collapsedPids = new();
    private List<TreeNode> _roots = new();
    private Dictionary<int, TreeNode> _allNodes = new();
    private ProcessTreeNodeRow? _selectedRow;

    public ObservableCollection<ProcessTreeNodeRow> VisibleRows { get; } = new();

    public ProcessTreeNodeRow? SelectedRow
    {
        get => _selectedRow;
        set => Set(ref _selectedRow, value);
    }

    public void UpdateFromSnapshot(
        PortSnapshot snap,
        Func<int, IReadOnlyList<string>> servicesForPid,
        string? searchText,
        int protocolFilter,
        bool onlyListening,
        bool onlyExternal)
    {
        string? query = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
        var serviceCache = new Dictionary<int, string>();

        string GetServices(int pid)
        {
            if (!serviceCache.TryGetValue(pid, out var s))
            {
                var list = servicesForPid(pid);
                s = list.Count > 0 ? string.Join(", ", list) : "";
                serviceCache[pid] = s;
            }
            return s;
        }

        var statsByPid = new Dictionary<int, PidStats>();

        // 1. 聚合匹配过滤条件的 TCP 连接（含 LISTEN）
        if (protocolFilter is 0 or 1)
        {
            foreach (var c in snap.Connections)
            {
                if (protocolFilter == 1 && c.Protocol != Protocol.Tcp) continue;
                if (onlyListening && !c.IsListening) continue;

                bool isExternal = IsExternalAddress(c.RemoteAddress);
                if (onlyExternal && !isExternal) continue;

                snap.Processes.TryGetValue(c.Pid, out var proc);
                if (query is not null && !MatchesSearch(
                        query,
                        c.LocalPort,
                        c.Pid,
                        proc,
                        GetServices(c.Pid),
                        $"{c.LocalAddress}:{c.LocalPort}",
                        c.RemoteAddress is null ? "-" : $"{c.RemoteAddress}:{c.RemotePort}"))
                {
                    continue;
                }

                if (!statsByPid.TryGetValue(c.Pid, out var st))
                {
                    st = new PidStats();
                    statsByPid[c.Pid] = st;
                }

                st.ConnectionCount++;
                if (isExternal) st.ExternalCount++;
                if (c.IsListening) st.ListeningPorts.Add((c.Protocol, c.LocalPort));
            }
        }

        // 2. 聚合匹配过滤条件的 UDP 监听端点
        if (protocolFilter is 0 or 2 && !onlyExternal)
        {
            foreach (var l in snap.Listeners)
            {
                if (l.Protocol != Protocol.Udp) continue;

                snap.Processes.TryGetValue(l.Pid, out var proc);
                if (query is not null && !MatchesSearch(
                        query,
                        l.Port,
                        l.Pid,
                        proc,
                        GetServices(l.Pid),
                        $"{l.Address}:{l.Port}",
                        "-"))
                {
                    continue;
                }

                if (!statsByPid.TryGetValue(l.Pid, out var st))
                {
                    st = new PidStats();
                    statsByPid[l.Pid] = st;
                }

                st.ConnectionCount++;
                st.ListeningPorts.Add((Protocol.Udp, l.Port));
            }
        }

        // 3. 为所有活跃 PID 创建节点
        var nodes = new Dictionary<int, TreeNode>(statsByPid.Count * 2);
        foreach (var (pid, st) in statsByPid)
        {
            snap.Processes.TryGetValue(pid, out var proc);
            var (portsText, firstPort) = FormatListeningPorts(st.ListeningPorts);
            nodes[pid] = new TreeNode
            {
                Pid = pid,
                ParentPid = proc?.ParentPid,
                Name = proc?.Name ?? $"PID {pid}",
                Path = proc?.Path ?? "",
                CommandLine = proc?.CommandLine ?? "",
                Services = GetServices(pid),
                ListeningCount = st.ListeningPorts.Count,
                ConnectionCount = st.ConnectionCount,
                ExternalCount = st.ExternalCount,
                ListeningPortsText = portsText,
                FirstListeningPort = firstPort,
                IsAncestorOnly = false,
            };
        }

        // 4. 沿 ParentPid 补齐结构性祖先节点（防循环）
        foreach (int activePid in statsByPid.Keys)
        {
            int cur = activePid;
            var visited = new HashSet<int> { activePid };

            for (int hop = 0; hop < MaxAncestorHops; hop++)
            {
                int? ppid = snap.Processes.TryGetValue(cur, out var curProc) ? curProc.ParentPid : null;
                if (ppid is not { } parentPid || parentPid <= 0 || parentPid == cur)
                    break;
                if (!visited.Add(parentPid))
                    break;

                if (nodes.ContainsKey(parentPid))
                {
                    cur = parentPid;
                    continue;
                }

                if (!snap.Processes.TryGetValue(parentPid, out var parentProc))
                    break;

                nodes[parentPid] = new TreeNode
                {
                    Pid = parentPid,
                    ParentPid = parentProc.ParentPid,
                    Name = parentProc.Name,
                    Path = parentProc.Path ?? "",
                    CommandLine = parentProc.CommandLine ?? "",
                    Services = GetServices(parentPid),
                    ListeningCount = 0,
                    ConnectionCount = 0,
                    ExternalCount = 0,
                    ListeningPortsText = "",
                    FirstListeningPort = null,
                    IsAncestorOnly = true,
                };
                cur = parentPid;
            }
        }

        // 5. 构建父子边（严格防止环路）
        var roots = new List<TreeNode>();
        foreach (var node in nodes.Values)
        {
            if (node.ParentPid is { } ppid &&
                ppid != node.Pid &&
                nodes.TryGetValue(ppid, out var parentNode) &&
                !WouldCreateCycle(node, parentNode))
            {
                node.Parent = parentNode;
                parentNode.Children.Add(node);
            }
        }

        foreach (var node in nodes.Values)
        {
            if (node.Parent is null)
                roots.Add(node);
        }

        // 6. 计算子树权重并排序根节点及同级节点
        foreach (var root in roots)
            ComputeAndSortSubtree(root);

        SortNodes(roots);

        _roots = roots;
        _allNodes = nodes;

        // 清理已退出很久的折叠 PID，防止长时间运行内存增长
        if (_collapsedPids.Count > 256)
            _collapsedPids.RemoveWhere(pid => !snap.Processes.ContainsKey(pid) && !nodes.ContainsKey(pid));

        RebuildVisibleRows();
    }

    public void ToggleExpand(int pid)
    {
        if (!_allNodes.TryGetValue(pid, out var node) || node.Children.Count == 0)
            return;

        if (!_collapsedPids.Remove(pid))
            _collapsedPids.Add(pid);

        RebuildVisibleRows();
    }

    public void ExpandAll()
    {
        if (_collapsedPids.Count == 0) return;
        _collapsedPids.Clear();
        RebuildVisibleRows();
    }

    public void CollapseAll()
    {
        bool changed = false;
        foreach (var node in _allNodes.Values)
        {
            if (node.Children.Count > 0 && _collapsedPids.Add(node.Pid))
                changed = true;
        }
        if (changed)
            RebuildVisibleRows();
    }

    private void RebuildVisibleRows()
    {
        int? savedSelectedPid = SelectedRow?.Pid;

        var flat = new List<ProcessTreeNodeRow>(_allNodes.Count);
        var visited = new HashSet<int>(_allNodes.Count);
        foreach (var root in _roots)
            EmitNode(root, 0, flat, visited);

        // 原地增量替换，避免 1 秒刷新导致 DataGrid 闪烁和滚动条跳动
        for (int i = 0; i < flat.Count; i++)
        {
            if (i < VisibleRows.Count)
            {
                if (!VisibleRows[i].ContentEquals(flat[i]))
                    VisibleRows[i] = flat[i];
            }
            else
            {
                VisibleRows.Add(flat[i]);
            }
        }

        while (VisibleRows.Count > flat.Count)
            VisibleRows.RemoveAt(VisibleRows.Count - 1);

        if (savedSelectedPid is { } selPid)
        {
            var match = VisibleRows.FirstOrDefault(r => r.Pid == selPid);
            if (!ReferenceEquals(SelectedRow, match))
                SelectedRow = match;
        }
    }

    private void EmitNode(TreeNode node, int depth, List<ProcessTreeNodeRow> output, HashSet<int> visited)
    {
        if (!visited.Add(node.Pid))
            return;

        bool hasChildren = node.Children.Count > 0;
        bool isExpanded = !hasChildren || !_collapsedPids.Contains(node.Pid);

        output.Add(new ProcessTreeNodeRow
        {
            Pid = node.Pid,
            ParentPid = node.ParentPid,
            Name = node.Name,
            Path = node.Path,
            CommandLine = node.CommandLine,
            Services = node.Services,
            Depth = depth,
            HasChildren = hasChildren,
            IsExpanded = isExpanded,
            ListeningCount = node.ListeningCount,
            ConnectionCount = node.ConnectionCount,
            ExternalCount = node.ExternalCount,
            ListeningPortsText = node.ListeningPortsText,
            FirstListeningPort = node.FirstListeningPort,
            IsAncestorOnly = node.IsAncestorOnly,
        });

        if (hasChildren && isExpanded)
        {
            foreach (var child in node.Children)
                EmitNode(child, depth + 1, output, visited);
        }
    }

    private static bool WouldCreateCycle(TreeNode candidateChild, TreeNode candidateParent)
    {
        var cur = candidateParent;
        int guard = 0;
        while (cur is not null && guard++ < 64)
        {
            if (ReferenceEquals(cur, candidateChild))
                return true;
            cur = cur.Parent;
        }
        return false;
    }

    private static int ComputeAndSortSubtree(TreeNode node)
    {
        int total = node.ListeningCount + node.ConnectionCount;
        foreach (var child in node.Children)
            total += ComputeAndSortSubtree(child);

        node.SubtreeActivity = total;
        if (node.Children.Count > 1)
            SortNodes(node.Children);
        return total;
    }

    private static void SortNodes(List<TreeNode> list)
    {
        list.Sort((a, b) =>
        {
            int selfCmp = (b.ListeningCount + b.ConnectionCount).CompareTo(a.ListeningCount + a.ConnectionCount);
            if (selfCmp != 0) return selfCmp;

            int subCmp = b.SubtreeActivity.CompareTo(a.SubtreeActivity);
            if (subCmp != 0) return subCmp;

            int nameCmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            if (nameCmp != 0) return nameCmp;

            return a.Pid.CompareTo(b.Pid);
        });
    }

    private static (string Text, int? FirstPort) FormatListeningPorts(HashSet<(Protocol Protocol, int Port)> ports)
    {
        if (ports.Count == 0)
            return ("", null);

        var ordered = ports
            .OrderBy(p => p.Port)
            .ThenBy(p => p.Protocol == Protocol.Udp ? 1 : 0)
            .ToList();

        var tokens = ordered
            .Take(MaxDisplayPorts)
            .Select(p => p.Protocol == Protocol.Udp ? $"UDP:{p.Port}" : $":{p.Port}");

        string text = string.Join(", ", tokens);
        if (ordered.Count > MaxDisplayPorts)
            text += ", ...";

        return (text, ordered[0].Port);
    }

    private static bool IsExternalAddress(IPAddress? addr) =>
        addr is not null
        && !IPAddress.IsLoopback(addr)
        && !addr.Equals(IPAddress.Any)
        && !addr.Equals(IPAddress.IPv6Any);

    private static bool MatchesSearch(
        string query,
        int localPort,
        int pid,
        ProcessDetail? proc,
        string services,
        string localEndpoint,
        string remoteEndpoint)
    {
        if (localPort.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (KnownPorts.TryGetValue(localPort, out var tag) &&
            tag.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (proc is not null)
        {
            if (proc.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(proc.Path) &&
                proc.Path.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(proc.CommandLine) &&
                proc.CommandLine.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (localEndpoint.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (remoteEndpoint.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(services) &&
            services.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }
}
