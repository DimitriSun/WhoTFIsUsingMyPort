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
    public static TopologyGraph Build(ReplayState state, AggregateMode mode, bool showExternal, bool foldSystem)
    {
        var g = new TopologyGraph();
        var nodes = new Dictionary<string, TopoNode>();
        var edges = new Dictionary<(string, string), TopoEdge>();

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
                return "系统服务";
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

        // 端口模式节点：按进程分组时设置组信息（进程名画在组框上，节点只标端口号）
        void SetPortNodeGroup(TopoNode node, int pid)
        {
            if (mode == AggregateMode.PortWithProcess)
            {
                node.GroupId = ProcId(pid);
                node.GroupLabel = ProcLabel(pid);
            }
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
                        SetPortNodeGroup(pn, lpid);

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
                            SetPortNodeGroup(cp, cpid);
                            AddEdge(cp.Id, pn.Id, c.RemotePort?.ToString());
                        }
                    }
                    else
                    {
                        var from = ProcId(c.Pid);
                        var to = ProcId(lpid);
                        AddEdge(from, to, c.RemotePort?.ToString());
                        GetNode(from, ProcLabel(c.Pid), "proc").Weight++;
                        GetNode(to, ProcLabel(lpid), "proc").Weight++;
                    }
                }
            }
            else if (showExternal)
            {
                g.ExternalConnCount++;
                var (extId, extLabel) = mode == AggregateMode.RemoteNet
                    ? ExtNet(remote)
                    : ("ext:all", "外网");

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
                    listenerByPort.TryGetValue(key, out var ownerPid);
                    SetPortNodeGroup(pn, ownerPid);
                    AddEdge(pn.Id, extId);
                    GetNode(extId, extLabel, "ext").Weight++;
                }
                else
                {
                    var from = ProcId(c.Pid);
                    AddEdge(from, extId);
                    GetNode(from, ProcLabel(c.Pid), "proc").Weight++;
                    GetNode(extId, extLabel, "ext").Weight++;
                }
            }
        }

        // port 模式额外加监听节点（无连接的端口也显示）
        if (mode is AggregateMode.Port or AggregateMode.PortWithProcess)
        {
            foreach (var l in state.Listeners)
            {
                var key = (ProtoName(l.Protocol), l.Port);
                if (!portNodes.ContainsKey(key))
                {
                    var pn = GetNode($"port:{key.Item1}:{key.Item2}", key.Item2.ToString(), "port");
                    SetPortNodeGroup(pn, l.Pid);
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
