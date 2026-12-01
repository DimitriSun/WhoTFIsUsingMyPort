using SkiaSharp;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.Controls;

/// <summary>拓扑图布局模式。</summary>
public enum TopologyLayoutMode
{
    /// <summary>三列 Metro 泳道（进程/源 | 监听端口 | 外部目标），500+ 端口毫秒级完成。</summary>
    Layered,

    /// <summary>确定性货架装箱（Shelf Bin-Packing）进程容器 + 紧凑端口网格，无重叠迭代。</summary>
    GroupedGrid,

    /// <summary>Barnes-Hut 四叉树 O(N log N) 力导向布局，支持基于上一帧位置的热启动。</summary>
    ForceDirected,
}

/// <summary>拓扑布局计算结果（纯世界坐标，与视口缩放/平移解耦）。</summary>
public sealed class TopologyLayoutResult
{
    public Dictionary<string, SKPoint> NodePositions { get; init; } = new();
    public Dictionary<string, SKRect> GroupBoxes { get; init; } = new();
    public Dictionary<string, string> GroupLabels { get; init; } = new();
    public Dictionary<string, int> GroupChildCounts { get; init; } = new();
    public SKRect ContentBounds { get; init; }
    public float NodeRadius { get; init; }
}

/// <summary>
/// 高性能拓扑布局引擎（纯数学，无 UI 依赖，可在后台线程安全运行）。
/// 全部核心计算基于扁平数组与确定性装箱，彻底消除 O(G^2) 推开循环导致的卡顿。
/// </summary>
public static class TopologyLayoutEngine
{
    internal const float CollapsedBoxWidth = 176f;
    internal const float CollapsedBoxHeight = 44f;
    internal const float GroupHeaderHeight = 28f;

    public static TopologyLayoutResult Compute(
        TopologyGraph graph,
        TopologyLayoutMode mode,
        IReadOnlySet<string>? collapsedGroups = null,
        IReadOnlyDictionary<string, SKPoint>? previousPositions = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (graph.Nodes.Count == 0)
        {
            return new TopologyLayoutResult
            {
                ContentBounds = new SKRect(-200f, -150f, 200f, 150f),
                NodeRadius = 18f,
            };
        }

        var collapsed = collapsedGroups ?? (IReadOnlySet<string>)EmptySet.Instance;

        var groupLabels = new Dictionary<string, string>();
        var groupChildCounts = new Dictionary<string, int>();
        bool hasGroups = false;
        foreach (var node in graph.Nodes)
        {
            if (node.GroupId is { } gid)
            {
                hasGroups = true;
                groupChildCounts.TryGetValue(gid, out int count);
                groupChildCounts[gid] = count + 1;
                if (!groupLabels.ContainsKey(gid))
                    groupLabels[gid] = string.IsNullOrWhiteSpace(node.GroupLabel) ? gid : node.GroupLabel;
            }
        }

        float nodeRadius = ComputeNodeRadius(graph.Nodes.Count, hasGroups, mode);

        return mode switch
        {
            TopologyLayoutMode.Layered => ComputeLayered(
                graph, collapsed, groupLabels, groupChildCounts, hasGroups, nodeRadius, ct),
            TopologyLayoutMode.GroupedGrid => ComputeGroupedGrid(
                graph, collapsed, groupLabels, groupChildCounts, hasGroups, nodeRadius, ct),
            TopologyLayoutMode.ForceDirected => ComputeForceDirected(
                graph, collapsed, previousPositions, groupLabels, groupChildCounts, hasGroups, nodeRadius, ct),
            _ => ComputeLayered(
                graph, collapsed, groupLabels, groupChildCounts, hasGroups, nodeRadius, ct),
        };
    }

    private static float ComputeNodeRadius(int nodeCount, bool hasGroups, TopologyLayoutMode mode)
    {
        if (hasGroups && mode != TopologyLayoutMode.ForceDirected)
            return 13f;

        if (nodeCount <= 24) return 20f;
        if (nodeCount <= 60) return 17f;
        if (nodeCount <= 150) return 14.5f;
        return 12.5f;
    }

    // =========================================================================
    // 1. Layered Layout (3-Column Metro Swimlanes — <5ms for 500+ ports)
    // =========================================================================

    private static TopologyLayoutResult ComputeLayered(
        TopologyGraph graph,
        IReadOnlySet<string> collapsed,
        Dictionary<string, string> groupLabels,
        Dictionary<string, int> groupChildCounts,
        bool hasGroups,
        float nodeRadius,
        CancellationToken ct)
    {
        var positions = new Dictionary<string, SKPoint>(graph.Nodes.Count);
        var groupBoxes = new Dictionary<string, SKRect>(groupLabels.Count);

        var procNodes = new List<TopoNode>();
        var portNodes = new List<TopoNode>();
        var extNodes = new List<TopoNode>();

        foreach (var n in graph.Nodes)
        {
            switch (n.Kind)
            {
                case "proc":
                    procNodes.Add(n);
                    break;
                case "ext":
                    extNodes.Add(n);
                    break;
                default:
                    portNodes.Add(n);
                    break;
            }
        }

        extNodes.Sort(CompareNodesByImportance);

        if (procNodes.Count > 0 && portNodes.Count == 0)
        {
            LayoutProcSwimlanes(graph, procNodes, extNodes, positions, ct);
        }
        else if (hasGroups)
        {
            LayoutGroupedPortSwimlanes(graph, portNodes, procNodes, extNodes, collapsed, positions, groupBoxes, ct);
        }
        else
        {
            LayoutFlatPortSwimlanes(portNodes, procNodes, extNodes, positions, ct);
        }

        var bounds = ComputeContentBounds(positions, groupBoxes, nodeRadius);
        return new TopologyLayoutResult
        {
            NodePositions = positions,
            GroupBoxes = groupBoxes,
            GroupLabels = groupLabels,
            GroupChildCounts = groupChildCounts,
            ContentBounds = bounds,
            NodeRadius = nodeRadius,
        };
    }

    private static void LayoutProcSwimlanes(
        TopologyGraph graph,
        List<TopoNode> procNodes,
        List<TopoNode> extNodes,
        Dictionary<string, SKPoint> positions,
        CancellationToken ct)
    {
        var procIds = new HashSet<string>(procNodes.Count);
        foreach (var n in procNodes) procIds.Add(n.Id);

        var inInternal = new Dictionary<string, int>(procNodes.Count);
        var outInternal = new Dictionary<string, int>(procNodes.Count);
        foreach (var e in graph.Edges)
        {
            if (procIds.Contains(e.From) && procIds.Contains(e.To) && e.From != e.To)
            {
                outInternal.TryGetValue(e.From, out int oc);
                outInternal[e.From] = oc + e.Count;
                inInternal.TryGetValue(e.To, out int ic);
                inInternal[e.To] = ic + e.Count;
            }
        }

        var leftLane = new List<TopoNode>();
        var centerLane = new List<TopoNode>();

        foreach (var n in procNodes)
        {
            inInternal.TryGetValue(n.Id, out int inDeg);
            outInternal.TryGetValue(n.Id, out int outDeg);
            if (inDeg > 0 && inDeg >= outDeg)
                centerLane.Add(n);
            else
                leftLane.Add(n);
        }

        // 如果所有进程都在同一列且无内部入边，直接保持整洁主列（无需空列）
        leftLane.Sort(CompareNodesByImportance);
        centerLane.Sort(CompareNodesByImportance);

        const float cellW = 136f;
        const float cellH = 74f;
        const float laneGap = 240f;

        float cursorX = 0f;
        float maxLaneHeight = 0f;

        if (leftLane.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (w, h) = PlaceNodeColumnBlock(leftLane, cursorX, cellW, cellH, maxRowsPerSubCol: 14, positions);
            cursorX += w + laneGap;
            maxLaneHeight = MathF.Max(maxLaneHeight, h);
        }

        if (centerLane.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (w, h) = PlaceNodeColumnBlock(centerLane, cursorX, cellW, cellH, maxRowsPerSubCol: 14, positions);
            cursorX += w + laneGap;
            maxLaneHeight = MathF.Max(maxLaneHeight, h);
        }

        if (extNodes.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            PlaceNodeColumnBlock(extNodes, cursorX, cellW, cellH, maxRowsPerSubCol: 16, positions);
        }
    }

    private static void LayoutGroupedPortSwimlanes(
        TopologyGraph graph,
        List<TopoNode> portNodes,
        List<TopoNode> procNodes,
        List<TopoNode> extNodes,
        IReadOnlySet<string> collapsed,
        Dictionary<string, SKPoint> positions,
        Dictionary<string, SKRect> groupBoxes,
        CancellationToken ct)
    {
        var grouped = new Dictionary<string, List<TopoNode>>();
        var ungroupedPorts = new List<TopoNode>();

        foreach (var n in portNodes)
        {
            if (n.GroupId is { } gid)
            {
                if (!grouped.TryGetValue(gid, out var list))
                {
                    list = new List<TopoNode>();
                    grouped[gid] = list;
                }
                list.Add(n);
            }
            else
            {
                ungroupedPorts.Add(n);
            }
        }

        // 计算组间内部流量方向（优先把发起方组放在偏左泳道）
        var nodeToGroup = new Dictionary<string, string>(portNodes.Count);
        foreach (var n in portNodes)
        {
            if (n.GroupId is { } gid)
                nodeToGroup[n.Id] = gid;
        }

        var groupOutInternal = new Dictionary<string, int>();
        var groupInInternal = new Dictionary<string, int>();
        foreach (var e in graph.Edges)
        {
            if (nodeToGroup.TryGetValue(e.From, out var gFrom) &&
                nodeToGroup.TryGetValue(e.To, out var gTo) &&
                gFrom != gTo)
            {
                groupOutInternal.TryGetValue(gFrom, out int oc);
                groupOutInternal[gFrom] = oc + e.Count;
                groupInInternal.TryGetValue(gTo, out int ic);
                groupInInternal[gTo] = ic + e.Count;
            }
        }

        var specs = new List<GroupCardSpec>(grouped.Count);
        foreach (var (gid, members) in grouped)
        {
            ct.ThrowIfCancellationRequested();
            members.Sort(CompareNodesByImportance);
            int totalWeight = 0;
            foreach (var m in members) totalWeight += m.Weight;
            bool isCollapsed = collapsed.Contains(gid);
            var (w, h, cols) = MeasureGroupCard(members.Count, isCollapsed);

            groupOutInternal.TryGetValue(gid, out int gOut);
            groupInInternal.TryGetValue(gid, out int gIn);
            int laneBias = (gOut > 0 && gIn == 0) ? 0 : (gIn > 0 ? 2 : 1);

            specs.Add(new GroupCardSpec(gid, members, isCollapsed, w, h, cols, totalWeight, laneBias));
        }

        specs.Sort((a, b) =>
        {
            int c = b.TotalWeight.CompareTo(a.TotalWeight);
            if (c != 0) return c;
            c = b.Members.Count.CompareTo(a.Members.Count);
            if (c != 0) return c;
            return string.Compare(a.GroupId, b.GroupId, StringComparison.OrdinalIgnoreCase);
        });

        float cursorX = 0f;
        const float laneGapX = 36f;
        const float cardGapY = 20f;

        if (procNodes.Count > 0)
        {
            procNodes.Sort(CompareNodesByImportance);
            var (pw, _) = PlaceNodeColumnBlock(procNodes, cursorX, 130f, 68f, maxRowsPerSubCol: 14, positions);
            cursorX += pw + 180f;
        }

        if (specs.Count > 0)
        {
            int laneCount = specs.Count switch
            {
                <= 4 => 1,
                <= 12 => 2,
                <= 28 => 3,
                _ => 4,
            };

            var lanes = new List<GroupCardSpec>[laneCount];
            var laneHeights = new float[laneCount];
            var laneWidths = new float[laneCount];
            for (int i = 0; i < laneCount; i++)
                lanes[i] = new List<GroupCardSpec>();

            // 先按内部流向倾向分配，再使用最短列均衡（保证纵横比协调、绝无重叠）
            foreach (var spec in specs)
            {
                int targetLane;
                if (laneCount >= 2 && spec.LaneBias == 0 && laneHeights[0] <= laneHeights[1] + 240f)
                {
                    targetLane = 0;
                }
                else
                {
                    targetLane = 0;
                    float minH = laneHeights[0];
                    for (int i = 1; i < laneCount; i++)
                    {
                        if (laneHeights[i] < minH)
                        {
                            minH = laneHeights[i];
                            targetLane = i;
                        }
                    }
                }

                lanes[targetLane].Add(spec);
                if (laneHeights[targetLane] > 0f)
                    laneHeights[targetLane] += cardGapY;
                laneHeights[targetLane] += spec.Height;
                if (spec.Width > laneWidths[targetLane])
                    laneWidths[targetLane] = spec.Width;
            }

            float maxH = 0f;
            for (int i = 0; i < laneCount; i++)
                if (laneHeights[i] > maxH) maxH = laneHeights[i];

            for (int i = 0; i < laneCount; i++)
            {
                if (lanes[i].Count == 0) continue;
                float y = -laneHeights[i] * 0.5f;
                foreach (var spec in lanes[i])
                {
                    PlaceGroupCard(spec, cursorX, y, positions, groupBoxes);
                    y += spec.Height + cardGapY;
                }
                cursorX += laneWidths[i] + laneGapX;
            }
        }

        if (ungroupedPorts.Count > 0)
        {
            ungroupedPorts.Sort(CompareNodesByImportance);
            cursorX += 40f;
            var (uw, _) = PlaceNodeColumnBlock(ungroupedPorts, cursorX, 66f, 54f, maxRowsPerSubCol: 18, positions);
            cursorX += uw + 140f;
        }

        if (extNodes.Count > 0)
        {
            cursorX += 160f;
            PlaceNodeColumnBlock(extNodes, cursorX, 130f, 68f, maxRowsPerSubCol: 16, positions);
        }
    }

    private static void LayoutFlatPortSwimlanes(
        List<TopoNode> portNodes,
        List<TopoNode> procNodes,
        List<TopoNode> extNodes,
        Dictionary<string, SKPoint> positions,
        CancellationToken ct)
    {
        float cursorX = 0f;

        if (procNodes.Count > 0)
        {
            procNodes.Sort(CompareNodesByImportance);
            var (pw, _) = PlaceNodeColumnBlock(procNodes, cursorX, 130f, 68f, maxRowsPerSubCol: 14, positions);
            cursorX += pw + 200f;
        }

        var activePorts = new List<TopoNode>();
        var idlePorts = new List<TopoNode>();
        foreach (var p in portNodes)
        {
            if (p.Weight > 0) activePorts.Add(p);
            else idlePorts.Add(p);
        }

        activePorts.Sort(CompareNodesByImportance);
        idlePorts.Sort(CompareNodesByImportance);

        if (activePorts.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (aw, _) = PlaceNodeColumnBlock(activePorts, cursorX, 74f, 56f, maxRowsPerSubCol: 16, positions);
            cursorX += aw + 140f;
        }

        if (idlePorts.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (iw, _) = PlaceNodeColumnBlock(idlePorts, cursorX, 66f, 52f, maxRowsPerSubCol: 20, positions);
            cursorX += iw + 160f;
        }

        if (extNodes.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            PlaceNodeColumnBlock(extNodes, cursorX + 40f, 132f, 68f, maxRowsPerSubCol: 16, positions);
        }
    }

    // =========================================================================
    // 2. GroupedGrid Layout (Deterministic Shelf Bin-Packing — <5ms for 500+ ports)
    // =========================================================================

    private static TopologyLayoutResult ComputeGroupedGrid(
        TopologyGraph graph,
        IReadOnlySet<string> collapsed,
        Dictionary<string, string> groupLabels,
        Dictionary<string, int> groupChildCounts,
        bool hasGroups,
        float nodeRadius,
        CancellationToken ct)
    {
        var positions = new Dictionary<string, SKPoint>(graph.Nodes.Count);
        var groupBoxes = new Dictionary<string, SKRect>(groupLabels.Count);

        var extNodes = new List<TopoNode>();
        var ungroupedInternal = new List<TopoNode>();
        var grouped = new Dictionary<string, List<TopoNode>>();

        foreach (var n in graph.Nodes)
        {
            if (n.Kind == "ext")
            {
                extNodes.Add(n);
            }
            else if (n.GroupId is { } gid)
            {
                if (!grouped.TryGetValue(gid, out var list))
                {
                    list = new List<TopoNode>();
                    grouped[gid] = list;
                }
                list.Add(n);
            }
            else
            {
                ungroupedInternal.Add(n);
            }
        }

        extNodes.Sort(CompareNodesByImportance);
        ungroupedInternal.Sort(CompareNodesByImportance);

        float rightEdge = 0f;
        float centerY = 0f;

        if (hasGroups && grouped.Count > 0)
        {
            var specs = new List<GroupCardSpec>(grouped.Count);
            float totalArea = 0f;
            float maxCardW = 0f;
            const float gapX = 22f;
            const float gapY = 22f;

            foreach (var (gid, members) in grouped)
            {
                ct.ThrowIfCancellationRequested();
                members.Sort(CompareNodesByImportance);
                int totalWeight = 0;
                foreach (var m in members) totalWeight += m.Weight;
                bool isCollapsed = collapsed.Contains(gid);
                var (w, h, cols) = MeasureGroupCard(members.Count, isCollapsed);

                specs.Add(new GroupCardSpec(gid, members, isCollapsed, w, h, cols, totalWeight, 0));
                totalArea += (w + gapX) * (h + gapY);
                if (w > maxCardW) maxCardW = w;
            }

            // First-Fit Decreasing Height (FFDH) 货架装箱
            specs.Sort((a, b) =>
            {
                int c = b.Height.CompareTo(a.Height);
                if (c != 0) return c;
                c = b.Width.CompareTo(a.Width);
                if (c != 0) return c;
                return b.TotalWeight.CompareTo(a.TotalWeight);
            });

            float targetWidth = MathF.Max(maxCardW, MathF.Sqrt(totalArea * (16f / 9f)));
            var shelves = new List<Shelf>();

            foreach (var spec in specs)
            {
                ct.ThrowIfCancellationRequested();
                int bestShelf = -1;
                for (int i = 0; i < shelves.Count; i++)
                {
                    var s = shelves[i];
                    if (s.UsedWidth + spec.Width <= targetWidth && spec.Height <= s.Height + 0.01f)
                    {
                        bestShelf = i;
                        break;
                    }
                }

                if (bestShelf >= 0)
                {
                    var s = shelves[bestShelf];
                    float x = s.UsedWidth;
                    PlaceGroupCard(spec, x, s.Y, positions, groupBoxes);
                    s.UsedWidth = x + spec.Width + gapX;
                    shelves[bestShelf] = s;
                    if (x + spec.Width > rightEdge) rightEdge = x + spec.Width;
                }
                else
                {
                    float y = shelves.Count == 0
                        ? 0f
                        : shelves[^1].Y + shelves[^1].Height + gapY;
                    PlaceGroupCard(spec, 0f, y, positions, groupBoxes);
                    shelves.Add(new Shelf(y, spec.Height, spec.Width + gapX));
                    if (spec.Width > rightEdge) rightEdge = spec.Width;
                }
            }

            float totalHeight = shelves.Count == 0 ? 0f : shelves[^1].Y + shelves[^1].Height;

            if (ungroupedInternal.Count > 0)
            {
                float startY = totalHeight + 48f;
                const float cellW = 72f;
                const float cellH = 56f;
                int cols = Math.Max(1, (int)MathF.Floor(MathF.Max(rightEdge, 480f) / cellW));
                for (int i = 0; i < ungroupedInternal.Count; i++)
                {
                    int r = i / cols;
                    int c = i % cols;
                    positions[ungroupedInternal[i].Id] = new SKPoint((c + 0.5f) * cellW, startY + (r + 0.5f) * cellH);
                }
                int rows = (ungroupedInternal.Count + cols - 1) / cols;
                totalHeight = startY + rows * cellH;
            }

            centerY = totalHeight * 0.5f;
        }
        else if (ungroupedInternal.Count > 0)
        {
            bool hasProc = ungroupedInternal.Any(n => n.Kind == "proc");
            float cellW = hasProc ? 132f : 72f;
            float cellH = hasProc ? 84f : 56f;
            int n = ungroupedInternal.Count;
            int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n * (16.0 / 9.0) * (cellH / cellW))));
            int rows = (n + cols - 1) / cols;

            for (int i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                int r = i / cols;
                int c = i % cols;
                positions[ungroupedInternal[i].Id] = new SKPoint((c + 0.5f) * cellW, (r + 0.5f) * cellH);
            }

            rightEdge = cols * cellW;
            centerY = rows * cellH * 0.5f;
        }

        if (extNodes.Count > 0)
        {
            float extX = rightEdge > 0f ? rightEdge + 180f : 0f;
            const float extCellW = 136f;
            const float extCellH = 68f;
            int maxRows = 14;
            int subCols = (extNodes.Count + maxRows - 1) / maxRows;
            int rows = (extNodes.Count + subCols - 1) / subCols;
            float totalH = rows * extCellH;
            float topY = centerY - totalH * 0.5f;

            for (int i = 0; i < extNodes.Count; i++)
            {
                int sc = i / rows;
                int r = i % rows;
                positions[extNodes[i].Id] = new SKPoint(
                    extX + (sc + 0.5f) * extCellW,
                    topY + (r + 0.5f) * extCellH);
            }
        }

        var bounds = ComputeContentBounds(positions, groupBoxes, nodeRadius);
        return new TopologyLayoutResult
        {
            NodePositions = positions,
            GroupBoxes = groupBoxes,
            GroupLabels = groupLabels,
            GroupChildCounts = groupChildCounts,
            ContentBounds = bounds,
            NodeRadius = nodeRadius,
        };
    }

    // =========================================================================
    // 3. ForceDirected Layout (Barnes-Hut Quadtree O(N log N) + Warm Start)
    // =========================================================================

    private static TopologyLayoutResult ComputeForceDirected(
        TopologyGraph graph,
        IReadOnlySet<string> collapsed,
        IReadOnlyDictionary<string, SKPoint>? previousPositions,
        Dictionary<string, string> groupLabels,
        Dictionary<string, int> groupChildCounts,
        bool hasGroups,
        float nodeRadius,
        CancellationToken ct)
    {
        var nodes = graph.Nodes;
        var positions = new Dictionary<string, SKPoint>(nodes.Count);
        var groupBoxes = new Dictionary<string, SKRect>(groupLabels.Count);

        // 构建模拟实体：折叠组视作单个超级实体，其余节点各自一个实体
        var nodeToEntity = new Dictionary<string, int>(nodes.Count);
        var entityKeys = new List<string>(nodes.Count);
        var entityMass = new List<double>(nodes.Count);
        var entityGroupIndex = new List<int>(nodes.Count);
        var collapsedGroupEntity = new Dictionary<string, int>();
        var groupIndexMap = new Dictionary<string, int>();

        int GetGroupIdx(string? gid)
        {
            if (gid is null) return -1;
            if (!groupIndexMap.TryGetValue(gid, out int idx))
            {
                idx = groupIndexMap.Count;
                groupIndexMap[gid] = idx;
            }
            return idx;
        }

        foreach (var n in nodes)
        {
            if (n.GroupId is { } gid && collapsed.Contains(gid))
            {
                if (!collapsedGroupEntity.TryGetValue(gid, out int eIdx))
                {
                    eIdx = entityKeys.Count;
                    collapsedGroupEntity[gid] = eIdx;
                    entityKeys.Add($"__group__:{gid}");
                    entityMass.Add(1.0);
                    entityGroupIndex.Add(GetGroupIdx(gid));
                }
                else
                {
                    entityMass[eIdx] += 0.35;
                }
                nodeToEntity[n.Id] = eIdx;
            }
            else
            {
                int eIdx = entityKeys.Count;
                entityKeys.Add(n.Id);
                entityMass.Add(1.0 + Math.Min(n.Weight, 30) * 0.04);
                entityGroupIndex.Add(GetGroupIdx(n.GroupId));
                nodeToEntity[n.Id] = eIdx;
            }
        }

        int m = entityKeys.Count;
        if (m == 0)
        {
            return new TopologyLayoutResult
            {
                ContentBounds = new SKRect(-200f, -150f, 200f, 150f),
                NodeRadius = nodeRadius,
            };
        }

        // 去重聚合边为扁平数组
        var edgeMap = new Dictionary<(int, int), int>(graph.Edges.Count);
        foreach (var e in graph.Edges)
        {
            if (!nodeToEntity.TryGetValue(e.From, out int u) ||
                !nodeToEntity.TryGetValue(e.To, out int v) ||
                u == v)
                continue;

            var key = u < v ? (u, v) : (v, u);
            edgeMap.TryGetValue(key, out int w);
            edgeMap[key] = w + e.Count;
        }

        int edgeCount = edgeMap.Count;
        var edgeU = new int[edgeCount];
        var edgeV = new int[edgeCount];
        var edgeW = new double[edgeCount];
        int ei = 0;
        foreach (var ((u, v), w) in edgeMap)
        {
            edgeU[ei] = u;
            edgeV[ei] = v;
            edgeW[ei] = 1.0 + Math.Log2(1.0 + w) * 0.25;
            ei++;
        }

        var x = new double[m];
        var y = new double[m];
        var vx = new double[m];
        var vy = new double[m];
        var mass = entityMass.ToArray();
        var groupIdx = entityGroupIndex.ToArray();
        var isWarm = new bool[m];

        // 热启动：优先复用 previousPositions，新节点尽量放在邻居或质心附近
        int warmCount = 0;
        double sumWarmX = 0, sumWarmY = 0;
        if (previousPositions is { Count: > 0 })
        {
            // 对折叠组，尝试取其任意成员的上一帧位置
            var collapsedFallbackPos = new Dictionary<string, SKPoint>();
            if (collapsedGroupEntity.Count > 0)
            {
                foreach (var n in nodes)
                {
                    if (n.GroupId is { } gid &&
                        collapsedGroupEntity.ContainsKey(gid) &&
                        !collapsedFallbackPos.ContainsKey(gid) &&
                        previousPositions.TryGetValue(n.Id, out var prevPt))
                    {
                        collapsedFallbackPos[gid] = prevPt;
                    }
                }
            }

            for (int i = 0; i < m; i++)
            {
                string key = entityKeys[i];
                if (previousPositions.TryGetValue(key, out var p))
                {
                    x[i] = p.X;
                    y[i] = p.Y;
                    isWarm[i] = true;
                    warmCount++;
                    sumWarmX += p.X;
                    sumWarmY += p.Y;
                }
                else if (key.StartsWith("__group__:", StringComparison.Ordinal) &&
                         collapsedFallbackPos.TryGetValue(key.Substring(10), out var gp))
                {
                    x[i] = gp.X;
                    y[i] = gp.Y;
                    isWarm[i] = true;
                    warmCount++;
                    sumWarmX += gp.X;
                    sumWarmY += gp.Y;
                }
            }
        }

        double centerX = warmCount > 0 ? sumWarmX / warmCount : 0.0;
        double centerY = warmCount > 0 ? sumWarmY / warmCount : 0.0;
        double initRadius = Math.Max(110.0, Math.Sqrt(m) * 44.0);

        // 为未热启动的节点提供稳定初始坐标（优先参考热启动邻居，否则黄金角螺旋）
        if (warmCount < m)
        {
            var neighborSumX = new double[m];
            var neighborSumY = new double[m];
            var neighborWarmCnt = new int[m];

            if (warmCount > 0)
            {
                for (int e = 0; e < edgeCount; e++)
                {
                    int u = edgeU[e];
                    int v = edgeV[e];
                    if (isWarm[u] && !isWarm[v])
                    {
                        neighborSumX[v] += x[u];
                        neighborSumY[v] += y[u];
                        neighborWarmCnt[v]++;
                    }
                    else if (isWarm[v] && !isWarm[u])
                    {
                        neighborSumX[u] += x[v];
                        neighborSumY[u] += y[v];
                        neighborWarmCnt[u]++;
                    }
                }
            }

            const double goldenAngle = 2.399963229728653;
            for (int i = 0; i < m; i++)
            {
                if (isWarm[i]) continue;
                uint h = StableHash(entityKeys[i]);
                if (neighborWarmCnt[i] > 0)
                {
                    double ang = (h % 3600) * (Math.PI / 1800.0);
                    x[i] = neighborSumX[i] / neighborWarmCnt[i] + Math.Cos(ang) * 42.0;
                    y[i] = neighborSumY[i] / neighborWarmCnt[i] + Math.Sin(ang) * 42.0;
                }
                else
                {
                    double r = initRadius * Math.Sqrt((i + 0.5) / m);
                    double ang = i * goldenAngle + (h & 0xFF) * 0.002;
                    x[i] = centerX + Math.Cos(ang) * r;
                    y[i] = centerY + Math.Sin(ang) * r;
                }
            }
        }

        double warmMatchRatio = (double)warmCount / m;
        int baseIters = m < 50 ? 180 : m < 200 ? 100 : 60;
        int iterations = warmMatchRatio > 0.70 ? Math.Max(20, baseIters / 2) : baseIters;

        double idealDist = Math.Clamp(Math.Sqrt(m) * 14.0 + 75.0, 88.0, 210.0);
        double repulsionK = idealDist * idealDist * 1.15;
        double softeningSq = 256.0;
        double springK = 0.042;
        double gravityK = 0.011;
        double groupCohesionK = 0.022;
        double maxStep = idealDist * 0.45;
        const double theta = 0.7;

        int groupCount = groupIndexMap.Count;
        double[]? gSumX = groupCount > 0 ? new double[groupCount] : null;
        double[]? gSumY = groupCount > 0 ? new double[groupCount] : null;
        int[]? gCnt = groupCount > 0 ? new int[groupCount] : null;

        BarnesHutTree? tree = m > 64 ? new BarnesHutTree(m) : null;

        for (int iter = 0; iter < iterations; iter++)
        {
            ct.ThrowIfCancellationRequested();

            // 1. 排斥力：N <= 64 直接扁平数组两两计算；N > 64 使用 Barnes-Hut 四叉树 O(N log N)
            if (tree is null)
            {
                for (int i = 0; i < m; i++)
                {
                    double xi = x[i], yi = y[i], mi = mass[i];
                    for (int j = i + 1; j < m; j++)
                    {
                        double dx = xi - x[j];
                        double dy = yi - y[j];
                        double distSq = dx * dx + dy * dy + softeningSq;
                        double invDist = 1.0 / Math.Sqrt(distSq);
                        double f = repulsionK * mi * mass[j] / distSq;
                        double fx = dx * invDist * f;
                        double fy = dy * invDist * f;
                        vx[i] += fx;
                        vy[i] += fy;
                        vx[j] -= fx;
                        vy[j] -= fy;
                    }
                }
            }
            else
            {
                tree.Build(x, y, mass, m);
                for (int i = 0; i < m; i++)
                {
                    tree.AccumulateRepulsion(
                        i, x[i], y[i], mass[i], theta, repulsionK, softeningSq,
                        ref vx[i], ref vy[i]);
                }
            }

            // 2. 弹簧引力（扁平边数组）
            for (int e = 0; e < edgeCount; e++)
            {
                int u = edgeU[e];
                int v = edgeV[e];
                double dx = x[v] - x[u];
                double dy = y[v] - y[u];
                double dist = Math.Sqrt(dx * dx + dy * dy + 1.0);
                double f = (dist - idealDist) * springK * edgeW[e];
                double fx = dx / dist * f;
                double fy = dy / dist * f;
                vx[u] += fx;
                vy[u] += fy;
                vx[v] -= fx;
                vy[v] -= fy;
            }

            // 3. 同组内聚力（有分组时让同进程端口自然聚拢）
            if (hasGroups && groupCount > 0 && gSumX is not null && gSumY is not null && gCnt is not null)
            {
                Array.Clear(gSumX);
                Array.Clear(gSumY);
                Array.Clear(gCnt);
                for (int i = 0; i < m; i++)
                {
                    int gi = groupIdx[i];
                    if (gi >= 0)
                    {
                        gSumX[gi] += x[i];
                        gSumY[gi] += y[i];
                        gCnt[gi]++;
                    }
                }
                for (int i = 0; i < m; i++)
                {
                    int gi = groupIdx[i];
                    if (gi >= 0 && gCnt[gi] > 1)
                    {
                        double gx = gSumX[gi] / gCnt[gi];
                        double gy = gSumY[gi] / gCnt[gi];
                        vx[i] += (gx - x[i]) * groupCohesionK;
                        vy[i] += (gy - y[i]) * groupCohesionK;
                    }
                }
            }

            // 4. 中心微弱引力 + 阻尼冷却更新
            double cooling = 1.0 - 0.55 * iter / iterations;
            double stepLimit = maxStep * cooling;
            for (int i = 0; i < m; i++)
            {
                vx[i] += (centerX - x[i]) * gravityK;
                vy[i] += (centerY - y[i]) * gravityK;
                vx[i] *= 0.80;
                vy[i] *= 0.80;

                double speed = Math.Sqrt(vx[i] * vx[i] + vy[i] * vy[i]);
                if (speed > stepLimit && speed > 1e-6)
                {
                    double scale = stepLimit / speed;
                    vx[i] *= scale;
                    vy[i] *= scale;
                }

                x[i] += vx[i];
                y[i] += vy[i];
            }
        }

        // 回写节点坐标
        foreach (var n in nodes)
        {
            int eIdx = nodeToEntity[n.Id];
            positions[n.Id] = new SKPoint((float)x[eIdx], (float)y[eIdx]);
        }

        // 计算组框
        if (hasGroups)
        {
            foreach (var (gid, eIdx) in collapsedGroupEntity)
            {
                float cx = (float)x[eIdx];
                float cy = (float)y[eIdx];
                groupBoxes[gid] = new SKRect(
                    cx - CollapsedBoxWidth * 0.5f,
                    cy - CollapsedBoxHeight * 0.5f,
                    cx + CollapsedBoxWidth * 0.5f,
                    cy + CollapsedBoxHeight * 0.5f);
            }

            var expandedMembers = new Dictionary<string, List<SKPoint>>();
            foreach (var n in nodes)
            {
                if (n.GroupId is { } gid && !collapsed.Contains(gid))
                {
                    if (!expandedMembers.TryGetValue(gid, out var list))
                    {
                        list = new List<SKPoint>();
                        expandedMembers[gid] = list;
                    }
                    list.Add(positions[n.Id]);
                }
            }

            foreach (var (gid, pts) in expandedMembers)
            {
                float minX = pts[0].X, maxX = pts[0].X;
                float minY = pts[0].Y, maxY = pts[0].Y;
                for (int i = 1; i < pts.Count; i++)
                {
                    var p = pts[i];
                    if (p.X < minX) minX = p.X;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.Y > maxY) maxY = p.Y;
                }

                float padX = 28f;
                float padTop = GroupHeaderHeight + 18f;
                float padBottom = 24f;
                float w = MathF.Max(120f, (maxX - minX) + padX * 2f);
                float midX = (minX + maxX) * 0.5f;
                groupBoxes[gid] = new SKRect(
                    midX - w * 0.5f,
                    minY - padTop,
                    midX + w * 0.5f,
                    maxY + padBottom);
            }
        }

        var bounds = ComputeContentBounds(positions, groupBoxes, nodeRadius);
        return new TopologyLayoutResult
        {
            NodePositions = positions,
            GroupBoxes = groupBoxes,
            GroupLabels = groupLabels,
            GroupChildCounts = groupChildCounts,
            ContentBounds = bounds,
            NodeRadius = nodeRadius,
        };
    }

    // =========================================================================
    // Shared Placement & Math Helpers
    // =========================================================================

    private static (float Width, float Height) PlaceNodeColumnBlock(
        List<TopoNode> nodes,
        float leftX,
        float cellW,
        float cellH,
        int maxRowsPerSubCol,
        Dictionary<string, SKPoint> positions)
    {
        int n = nodes.Count;
        if (n == 0) return (0f, 0f);

        int subCols = Math.Max(1, (n + maxRowsPerSubCol - 1) / maxRowsPerSubCol);
        int rows = (n + subCols - 1) / subCols;
        float totalW = subCols * cellW;
        float totalH = rows * cellH;
        float topY = -totalH * 0.5f;

        for (int i = 0; i < n; i++)
        {
            int sc = i / rows;
            int r = i % rows;
            positions[nodes[i].Id] = new SKPoint(
                leftX + (sc + 0.5f) * cellW,
                topY + (r + 0.5f) * cellH);
        }

        return (totalW, totalH);
    }

    private static (float Width, float Height, int Cols) MeasureGroupCard(int memberCount, bool isCollapsed)
    {
        if (isCollapsed)
            return (CollapsedBoxWidth, CollapsedBoxHeight, 1);

        const float cellW = 52f;
        const float cellH = 44f;
        const float padX = 14f;
        const float padTop = 8f;
        const float padBottom = 10f;

        int cols = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Max(1, memberCount) * 1.45)), 1, 9);
        int rows = (memberCount + cols - 1) / cols;
        float w = MathF.Max(148f, cols * cellW + padX * 2f);
        float h = GroupHeaderHeight + padTop + rows * cellH + padBottom;
        return (w, h, cols);
    }

    private static void PlaceGroupCard(
        GroupCardSpec spec,
        float x,
        float y,
        Dictionary<string, SKPoint> positions,
        Dictionary<string, SKRect> groupBoxes)
    {
        var box = new SKRect(x, y, x + spec.Width, y + spec.Height);
        groupBoxes[spec.GroupId] = box;

        if (spec.IsCollapsed)
        {
            var center = new SKPoint(box.MidX, box.MidY);
            foreach (var m in spec.Members)
                positions[m.Id] = center;
            return;
        }

        const float cellW = 52f;
        const float cellH = 44f;
        const float padTop = 8f;

        int count = spec.Members.Count;
        int cols = spec.Cols;
        float gridW = Math.Min(count, cols) * cellW;
        float startX = x + (spec.Width - gridW) * 0.5f;
        float startY = y + GroupHeaderHeight + padTop;

        for (int i = 0; i < count; i++)
        {
            int r = i / cols;
            int c = i % cols;
            positions[spec.Members[i].Id] = new SKPoint(
                startX + (c + 0.5f) * cellW,
                startY + (r + 0.5f) * cellH - 4f);
        }
    }

    private static SKRect ComputeContentBounds(
        Dictionary<string, SKPoint> positions,
        Dictionary<string, SKRect> groupBoxes,
        float nodeRadius)
    {
        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;
        float nodePad = nodeRadius + 44f;

        foreach (var p in positions.Values)
        {
            if (p.X - nodePad < minX) minX = p.X - nodePad;
            if (p.X + nodePad > maxX) maxX = p.X + nodePad;
            if (p.Y - nodePad < minY) minY = p.Y - nodePad;
            if (p.Y + nodePad > maxY) maxY = p.Y + nodePad;
        }

        foreach (var b in groupBoxes.Values)
        {
            if (b.Left - 24f < minX) minX = b.Left - 24f;
            if (b.Right + 24f > maxX) maxX = b.Right + 24f;
            if (b.Top - 24f < minY) minY = b.Top - 24f;
            if (b.Bottom + 24f > maxY) maxY = b.Bottom + 24f;
        }

        if (minX > maxX || minY > maxY)
            return new SKRect(-200f, -150f, 200f, 150f);

        float w = maxX - minX;
        float h = maxY - minY;
        if (w < 240f)
        {
            float pad = (240f - w) * 0.5f;
            minX -= pad;
            maxX += pad;
        }
        if (h < 180f)
        {
            float pad = (180f - h) * 0.5f;
            minY -= pad;
            maxY += pad;
        }

        return new SKRect(minX, minY, maxX, maxY);
    }

    private static int CompareNodesByImportance(TopoNode a, TopoNode b)
    {
        int c = b.Weight.CompareTo(a.Weight);
        if (c != 0) return c;
        if (a.Port.HasValue && b.Port.HasValue)
        {
            c = a.Port.Value.CompareTo(b.Port.Value);
            if (c != 0) return c;
        }
        return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
    }

    private static uint StableHash(string s)
    {
        uint h = 2166136261u;
        foreach (char ch in s)
        {
            h ^= ch;
            h *= 16777619u;
        }
        return h;
    }

    // =========================================================================
    // Helper Structs & Flat Array-Backed Barnes-Hut Quadtree
    // =========================================================================

    private readonly record struct GroupCardSpec(
        string GroupId,
        List<TopoNode> Members,
        bool IsCollapsed,
        float Width,
        float Height,
        int Cols,
        int TotalWeight,
        int LaneBias);

    private struct Shelf(float y, float height, float usedWidth)
    {
        public float Y = y;
        public float Height = height;
        public float UsedWidth = usedWidth;
    }

    private sealed class EmptySet : IReadOnlySet<string>
    {
        public static readonly EmptySet Instance = new();
        public int Count => 0;
        public bool Contains(string item) => false;
        public IEnumerator<string> GetEnumerator() => Enumerable.Empty<string>().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public bool IsProperSubsetOf(IEnumerable<string> other) => other.Any();
        public bool IsProperSupersetOf(IEnumerable<string> other) => false;
        public bool IsSubsetOf(IEnumerable<string> other) => true;
        public bool IsSupersetOf(IEnumerable<string> other) => !other.Any();
        public bool Overlaps(IEnumerable<string> other) => false;
        public bool SetEquals(IEnumerable<string> other) => !other.Any();
    }

    /// <summary>扁平数组池化的 Barnes-Hut 四叉树（零每轮堆分配）。</summary>
    private sealed class BarnesHutTree
    {
        private const int MaxDepth = 22;

        private struct Node
        {
            public double MinX;
            public double MinY;
            public double Size;
            public double Mass;
            public double ComX;
            public double ComY;
            public int BodyIndex; // -1 = 空, >= 0 = 单体叶, -2 = 内部节点/聚集叶
            public int C0, C1, C2, C3;
        }

        private Node[] _nodes;
        private int _count;
        private int[] _stack;

        public BarnesHutTree(int expectedBodies)
        {
            _nodes = new Node[Math.Max(64, expectedBodies * 4)];
            _stack = new int[128];
        }

        public void Build(double[] x, double[] y, double[] mass, int n)
        {
            double minX = x[0], maxX = x[0], minY = y[0], maxY = y[0];
            for (int i = 1; i < n; i++)
            {
                if (x[i] < minX) minX = x[i];
                if (x[i] > maxX) maxX = x[i];
                if (y[i] < minY) minY = y[i];
                if (y[i] > maxY) maxY = y[i];
            }

            double size = Math.Max(maxX - minX, maxY - minY) + 4.0;
            if (size < 16.0) size = 16.0;

            _count = 0;
            AllocNode(minX - 2.0, minY - 2.0, size);

            for (int i = 0; i < n; i++)
                Insert(0, i, x[i], y[i], mass[i], x, y, mass, 0);
        }

        private int AllocNode(double minX, double minY, double size)
        {
            if (_count >= _nodes.Length)
                Array.Resize(ref _nodes, _nodes.Length * 2);

            int idx = _count++;
            _nodes[idx] = new Node
            {
                MinX = minX,
                MinY = minY,
                Size = size,
                Mass = 0,
                ComX = 0,
                ComY = 0,
                BodyIndex = -1,
                C0 = -1,
                C1 = -1,
                C2 = -1,
                C3 = -1,
            };
            return idx;
        }

        private void Insert(
            int nodeIdx,
            int bodyIdx,
            double bx,
            double by,
            double bm,
            double[] allX,
            double[] allY,
            double[] allM,
            int depth)
        {
            ref var node = ref _nodes[nodeIdx];

            if (node.BodyIndex == -1)
            {
                node.BodyIndex = bodyIdx;
                node.Mass = bm;
                node.ComX = bx;
                node.ComY = by;
                return;
            }

            // 更新质心
            double newMass = node.Mass + bm;
            node.ComX = (node.ComX * node.Mass + bx * bm) / newMass;
            node.ComY = (node.ComY * node.Mass + by * bm) / newMass;
            node.Mass = newMass;

            if (depth >= MaxDepth)
            {
                node.BodyIndex = -2;
                return;
            }

            if (node.BodyIndex >= 0)
            {
                int existing = node.BodyIndex;
                node.BodyIndex = -2;
                InsertIntoChild(nodeIdx, existing, allX[existing], allY[existing], allM[existing], allX, allY, allM, depth + 1);
            }

            InsertIntoChild(nodeIdx, bodyIdx, bx, by, bm, allX, allY, allM, depth + 1);
        }

        private void InsertIntoChild(
            int parentIdx,
            int bodyIdx,
            double bx,
            double by,
            double bm,
            double[] allX,
            double[] allY,
            double[] allM,
            int nextDepth)
        {
            double half = _nodes[parentIdx].Size * 0.5;
            double midX = _nodes[parentIdx].MinX + half;
            double midY = _nodes[parentIdx].MinY + half;
            int quad = (bx >= midX ? 1 : 0) + (by >= midY ? 2 : 0);

            int childIdx = quad switch
            {
                0 => _nodes[parentIdx].C0,
                1 => _nodes[parentIdx].C1,
                2 => _nodes[parentIdx].C2,
                _ => _nodes[parentIdx].C3,
            };

            if (childIdx == -1)
            {
                double cx = (quad & 1) != 0 ? midX : _nodes[parentIdx].MinX;
                double cy = (quad & 2) != 0 ? midY : _nodes[parentIdx].MinY;
                childIdx = AllocNode(cx, cy, half);
                switch (quad)
                {
                    case 0: _nodes[parentIdx].C0 = childIdx; break;
                    case 1: _nodes[parentIdx].C1 = childIdx; break;
                    case 2: _nodes[parentIdx].C2 = childIdx; break;
                    default: _nodes[parentIdx].C3 = childIdx; break;
                }
            }

            Insert(childIdx, bodyIdx, bx, by, bm, allX, allY, allM, nextDepth);
        }

        public void AccumulateRepulsion(
            int bodyIdx,
            double bx,
            double by,
            double bm,
            double theta,
            double repulsionK,
            double softeningSq,
            ref double vx,
            ref double vy)
        {
            int sp = 0;
            _stack[sp++] = 0;

            while (sp > 0)
            {
                int idx = _stack[--sp];
                ref readonly var node = ref _nodes[idx];
                if (node.Mass <= 0 || node.BodyIndex == bodyIdx)
                    continue;

                double dx = bx - node.ComX;
                double dy = by - node.ComY;
                double distSq = dx * dx + dy * dy + softeningSq;

                bool isLeaf = node.BodyIndex >= 0 || (node.C0 == -1 && node.C1 == -1 && node.C2 == -1 && node.C3 == -1);
                if (isLeaf || (node.Size * node.Size) < (theta * theta * distSq))
                {
                    double invDist = 1.0 / Math.Sqrt(distSq);
                    double f = repulsionK * bm * node.Mass / distSq;
                    vx += dx * invDist * f;
                    vy += dy * invDist * f;
                }
                else
                {
                    if (sp + 4 > _stack.Length)
                        Array.Resize(ref _stack, _stack.Length * 2);
                    if (node.C0 != -1) _stack[sp++] = node.C0;
                    if (node.C1 != -1) _stack[sp++] = node.C1;
                    if (node.C2 != -1) _stack[sp++] = node.C2;
                    if (node.C3 != -1) _stack[sp++] = node.C3;
                }
            }
        }
    }
}
