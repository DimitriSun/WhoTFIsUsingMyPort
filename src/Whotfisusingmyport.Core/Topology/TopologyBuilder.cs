using System.Net;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Replay;

namespace Whotfisusingmyport.Core.Topology;

/// <summary>
/// 拓扑构建：把某个时刻的状态（时间切片）聚合成箭头图。
/// - 内部互联：本机 localhost 连接，方向 = 发起方进程 → 监听方进程，边标注端口
/// - 外部连接：聚合成"外网"节点（可按 /24 拆分）
/// - 聚合维度：进程路径 / 进程名 / 端口 / 远程网段
/// </summary>
public static class TopologyBuilder
{
    public static TopologyGraph Build(
        ReplayState state,
        AggregateMode mode,
        bool showExternal,
        bool foldSystem,
        TopologyLabels? labels = null)
    {
        var sysLabel = labels?.SystemService ?? "系统服务";
        var extDefaultLabel = labels?.External ?? "外网";

        var g = new TopologyGraph();
        var nodes = new Dictionary<string, TopoNode>();
        var edges = new Dictionary<(string, string), TopoEdge>();
        var nodeDistinctPids = new Dictionary<string, HashSet<int>>();
        var extDistinctIps = new Dictionary<string, HashSet<string>>();

        TopoNode GetNode(string id, string label, string kind)
        {
            if (!nodes.TryGetValue(id, out var n))
            {
                n = new TopoNode { Id = id, Label = label, Kind = kind };
                nodes[id] = n;
            }
            return n;
        }

        void AddEdge(string from, string to, string? port = null)
        {
            var key = (from, to);
            if (!edges.TryGetValue(key, out var e))
            {
                e = new TopoEdge { From = from, To = to };
                edges[key] = e;
            }
            e.Count++;
            if (port is not null) e.PortLabel = port;
        }

        string ProcId(int pid)
        {
            var p = state.Processes.TryGetValue(pid, out var d) ? d : null;
            var name = p?.Name ?? $"PID {pid}";

            if (foldSystem && IsSystemProcess(name))
                return "sys:system";

            if (mode is AggregateMode.ProcessName or AggregateMode.RemoteNet)
                return $"name:{name}";

            var path = p?.Path;
            return string.IsNullOrEmpty(path) ? $"name:{name}" : $"path:{path}";
        }

        string ProcLabel(int pid)
        {
            var p = state.Processes.TryGetValue(pid, out var d) ? d : null;
            var name = p?.Name ?? $"PID {pid}";
            if (foldSystem && IsSystemProcess(name))
                return sysLabel;
            if (mode is AggregateMode.ProcessName or AggregateMode.RemoteNet)
                return name;
            var path = p?.Path;
            return string.IsNullOrEmpty(path) ? name : Path.GetFileName(path);
        }

        // 监听端口 → PID 索引（按 协议+端口 取第一个）
        var listenerByPort = new Dictionary<(string, int), int>();
        foreach (var l in state.Listeners)
        {
            var k = (ProtoName(l.Protocol), l.Port);
            if (!listenerByPort.ContainsKey(k)) listenerByPort[k] = l.Pid;
        }

        // PID → 第一个监听端口（出站连接归属用）
        var pidFirstPort = new Dictionary<int, (string, int)>();
        foreach (var kv in listenerByPort)
            if (!pidFirstPort.ContainsKey(kv.Value)) pidFirstPort[kv.Value] = kv.Key;

        var portNodes = new Dictionary<(string, int), TopoNode>();

        // 端口模式节点：按进程分组时设置组信息，并补充 PID/路径/端口/协议元数据
        void PopulatePortNode(TopoNode node, string proto, int port, int? ownerPid)
        {
            node.Protocol ??= proto;
            node.Port ??= port;
            if (ownerPid is int pid)
            {
                node.Pid ??= pid;
                if (state.Processes.TryGetValue(pid, out var proc) && !string.IsNullOrEmpty(proc.Path))
                    node.ProcessPath ??= proc.Path;

                if (mode == AggregateMode.PortWithProcess)
                {
                    node.GroupId = ProcId(pid);
                    node.GroupLabel = ProcLabel(pid);
                }
            }
        }

        void PopulateProcNode(TopoNode node, int pid)
        {
            if (!nodeDistinctPids.TryGetValue(node.Id, out var set))
                nodeDistinctPids[node.Id] = set = new HashSet<int>();
            set.Add(pid);
            node.ChildCount = set.Count;

            if (node.Id == "sys:system") return;

            node.Pid ??= pid;
            if (state.Processes.TryGetValue(pid, out var proc) && !string.IsNullOrEmpty(proc.Path))
                node.ProcessPath ??= proc.Path;

            if (node.Port is null && pidFirstPort.TryGetValue(pid, out var lp))
            {
                node.Protocol ??= lp.Item1;
                node.Port ??= lp.Item2;
            }
        }

        void TrackExtNode(TopoNode node, IPAddress remote)
        {
            if (!extDistinctIps.TryGetValue(node.Id, out var set))
                extDistinctIps[node.Id] = set = new HashSet<string>();
            set.Add(remote.ToString());
            node.ChildCount = set.Count;
        }

        foreach (var c in state.Connections)
        {
            if (c.State == "LISTEN" || c.RemoteAddress is null) continue;

            var remote = c.RemoteAddress;
            if (IPAddress.IsLoopback(remote))
            {
                // 内部互联：远端端口应是本机监听者
                if (listenerByPort.TryGetValue((ProtoName(c.Protocol), c.RemotePort ?? 0), out var lpid))
                {
                    g.InternalConnCount++;
                    if (mode is AggregateMode.Port or AggregateMode.PortWithProcess)
                    {
                        var key = (ProtoName(c.Protocol), c.RemotePort ?? 0);
                        if (!portNodes.TryGetValue(key, out var pn))
                        {
                            pn = GetNode($"port:{key.Item1}:{key.Item2}", key.Item2.ToString(), "port");
                            portNodes[key] = pn;
                        }
                        pn.Weight++;
                        PopulatePortNode(pn, key.Item1, key.Item2, lpid);

                        // 客户端本地端口也是监听端口 → 画"端口→端口"内部互连箭头（临时端口客户端不画）
                        var clientKey = (ProtoName(c.Protocol), c.LocalPort);
                        if (c.LocalPort != c.RemotePort && listenerByPort.TryGetValue(clientKey, out var cpid))
                        {
                            if (!portNodes.TryGetValue(clientKey, out var cp))
                            {
                                cp = GetNode($"port:{clientKey.Item1}:{clientKey.Item2}", clientKey.Item2.ToString(), "port");
                                portNodes[clientKey] = cp;
                            }
                            cp.Weight++;
                            PopulatePortNode(cp, clientKey.Item1, clientKey.Item2, cpid);
                            AddEdge(cp.Id, pn.Id, c.RemotePort?.ToString());
                        }
                    }
                    else
                    {
                        var from = ProcId(c.Pid);
                        var to = ProcId(lpid);
                        AddEdge(from, to, c.RemotePort?.ToString());

                        var fromNode = GetNode(from, ProcLabel(c.Pid), "proc");
                        fromNode.Weight++;
                        PopulateProcNode(fromNode, c.Pid);

                        var toNode = GetNode(to, ProcLabel(lpid), "proc");
                        toNode.Weight++;
                        PopulateProcNode(toNode, lpid);
                    }
                }
            }
            else if (showExternal)
            {
                g.ExternalConnCount++;
                var (extId, extLabel) = mode == AggregateMode.RemoteNet
                    ? ExtNet(remote)
                    : ("ext:all", extDefaultLabel);

                if (mode is AggregateMode.Port or AggregateMode.PortWithProcess)
                {
                    var key = (ProtoName(c.Protocol), c.LocalPort);
                    // 入站或监听端口出站：直接用本地监听端口
                    if (!listenerByPort.ContainsKey(key))
                    {
                        // 出站且本地端口是临时端口：归属到发起进程的监听端口（该进程的端口在对外通信）
                        // 进程无监听端口则跳过（纯客户端，端口模式无意义）
                        if (!pidFirstPort.TryGetValue(c.Pid, out key)) continue;
                    }
                    if (!portNodes.TryGetValue(key, out var pn))
                    {
                        pn = GetNode($"port:{key.Item1}:{key.Item2}", key.Item2.ToString(), "port");
                        portNodes[key] = pn;
                    }
                    pn.Weight++;
                    int? ownerPid = listenerByPort.TryGetValue(key, out var foundPid) ? foundPid : null;
                    PopulatePortNode(pn, key.Item1, key.Item2, ownerPid);
                    AddEdge(pn.Id, extId);

                    var extNode = GetNode(extId, extLabel, "ext");
                    extNode.Weight++;
                    TrackExtNode(extNode, remote);
                }
                else
                {
                    var from = ProcId(c.Pid);
                    AddEdge(from, extId);

                    var fromNode = GetNode(from, ProcLabel(c.Pid), "proc");
                    fromNode.Weight++;
                    PopulateProcNode(fromNode, c.Pid);

                    var extNode = GetNode(extId, extLabel, "ext");
                    extNode.Weight++;
                    TrackExtNode(extNode, remote);
                }
            }
        }

        // port 模式额外加监听节点（无连接的端口也显示）
        if (mode is AggregateMode.Port or AggregateMode.PortWithProcess)
        {
            foreach (var l in state.Listeners)
            {
                var key = (ProtoName(l.Protocol), l.Port);
                if (!portNodes.TryGetValue(key, out var pn))
                {
                    pn = GetNode($"port:{key.Item1}:{key.Item2}", key.Item2.ToString(), "port");
                    portNodes[key] = pn;
                    PopulatePortNode(pn, key.Item1, key.Item2, l.Pid);
                }
                else
                {
                    PopulatePortNode(pn, key.Item1, key.Item2, l.Pid);
                }
            }
        }

        g.Nodes.AddRange(nodes.Values.OrderBy(n => n.Kind).ThenBy(n => n.Label));
        g.Edges.AddRange(edges.Values.OrderByDescending(e => e.Count));
        return g;
    }

    private static bool IsSystemProcess(string name) =>
        name.Equals("System", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Idle", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("svchost", StringComparison.OrdinalIgnoreCase);

    private static (string Id, string Label) ExtNet(IPAddress ip)
    {
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            var label = $"{b[0]}.{b[1]}.{b[2]}.0/24";
            return ($"ext:{label}", label);
        }
        return ($"ext:{ip}", ip.ToString());
    }

    private static string ProtoName(Protocol p) => p == Protocol.Tcp ? "tcp" : "udp";
}
