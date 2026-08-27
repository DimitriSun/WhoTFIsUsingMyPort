namespace Whotfisusingmyport.Core.Topology;

/// <summary>聚合维度。</summary>
public enum AggregateMode
{
    /// <summary>按进程路径聚合（PID 易变，路径是跨时间稳定锚点，默认）。</summary>
    ProcessPath,

    /// <summary>按进程名聚合。</summary>
    ProcessName,

    /// <summary>按端口聚合（节点 = 监听端口，权重 = 被连接数）。</summary>
    Port,

    /// <summary>按端口聚合，节点下方标注监听进程名。</summary>
    PortWithProcess,

    /// <summary>外部按远程网段 /24 聚合。</summary>
    RemoteNet,
}

public sealed class TopoNode
{
    public required string Id { get; init; }
    public required string Label { get; init; }

    /// <summary>proc | ext | port</summary>
    public required string Kind { get; init; }

    /// <summary>连接权重（port 模式 = 入站连接数）。</summary>
    public int Weight { get; set; }

    /// <summary>分组布局：组标识（如进程），端口节点按进程分组画方框。</summary>
    public string? GroupId { get; set; }

    /// <summary>组显示名（如进程名）。</summary>
    public string? GroupLabel { get; set; }
}

public sealed class TopoEdge
{
    public required string From { get; init; }
    public required string To { get; init; }
    public int Count { get; set; }

    /// <summary>内部互联时标注端口。</summary>
    public string? PortLabel { get; set; }
}

public sealed class TopologyGraph
{
    public List<TopoNode> Nodes { get; } = new();
    public List<TopoEdge> Edges { get; } = new();
    public int InternalConnCount { get; set; }
    public int ExternalConnCount { get; set; }
}
