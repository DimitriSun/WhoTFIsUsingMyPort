using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.Controls;

/// <summary>
/// 拓扑图渲染：
/// - 普通模式：力导向布局 + scale-to-fit + 节点位置动画过渡
/// - 分组模式（按端口带进程名）：每个进程一个方框，进程名标在框上，框内环形排列端口节点
/// 箭头边方向 = 发起方 → 监听方；边粗细 = 连接数。
/// </summary>
public sealed class TopologyView : Control
{
    private TopologyGraph? _graph;
    private Dictionary<string, Vector>? _target;        // 目标布局
    private Dictionary<string, Vector> _current = new(); // 当前渲染位置（动画插值）
    private Dictionary<string, Rect>? _targetBoxes;     // 目标布局的组框（分离后无重叠）
    private Size _layoutSize;
    private DispatcherTimer? _animTimer;
    private bool _animating;
    private Vector _lastCenter = new(0, 0);
    private bool _grouped;

    public TopologyGraph? Graph
    {
        get => _graph;
        set
        {
            _graph = value;
            _target = null;
            InvalidateVisual();
            EnsureAnimation();
        }
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (_graph is null || size.Width < 60 || size.Height < 60)
        {
            var hint = new FormattedText(Localization.Instance.Get("topo_no_data"), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.Gray);
            context.DrawText(hint, new Point(20, 20));
            return;
        }

        _grouped = _graph.Nodes.Any(n => n.GroupId is not null);

        // 布局尺寸变化或首次 → 重算目标布局
        if (_target is null || _layoutSize != size)
        {
            if (_grouped)
            {
                var (pos, boxes) = ComputeGroupLayout(_graph, size);
                _target = pos;
                _targetBoxes = boxes;
            }
            else
            {
                _target = ComputeLayout(_graph, size);
                _targetBoxes = null;
            }
            _layoutSize = size;
            _lastCenter = new Vector(size.Width / 2, size.Height / 2);
            foreach (var (id, pos) in _target)
            {
                if (!_current.ContainsKey(id))
                    _current[id] = _lastCenter;
            }
        }

        var renderPos = _current;

        if (_grouped && _targetBoxes is not null)
        {
            // 组框用目标布局（分离后无重叠），节点动画在其内移动
            foreach (var (gid, box) in _targetBoxes)
            {
                var bg = new SolidColorBrush(Color.FromArgb(0x40, 0x40, 0x6A, 0x80));
                var border = new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0x8A, 0xB0, 0xC0)), 1);
                context.DrawRectangle(bg, border, box, 8, 8);
                // 组名（框顶）
                var glabel = _graph.Nodes.FirstOrDefault(n => n.GroupId == gid)?.GroupLabel ?? gid;
                var gf = new FormattedText(glabel, CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, Typeface.Default, 13, new SolidColorBrush(Color.FromRgb(0x9A, 0xC8, 0xF0)));
                context.DrawText(gf, new Point(box.Center.X - gf.Width / 2, box.Top + 3));
            }
        }

        // 边（先画，避免盖住节点）
        foreach (var e in _graph.Edges)
        {
            if (!renderPos.TryGetValue(e.From, out var v1) || !renderPos.TryGetValue(e.To, out var v2)) continue;
            var p1 = (Point)v1;
            var p2 = (Point)v2;
            var thickness = 1 + Math.Min(e.Count, 8) * 0.6;
            var brush = e.To.StartsWith("ext:")
                ? new SolidColorBrush(Color.FromRgb(0xC0, 0x50, 0x50))
                : new SolidColorBrush(Color.FromRgb(0x50, 0x90, 0xD0));
            context.DrawLine(new Pen(brush, thickness), p1, p2);
            DrawArrow(context, p1, p2, brush);

            var mid = new Point((p1.X + p2.X) / 2, (p1.Y + p2.Y) / 2);
            var lf = new FormattedText(e.Count.ToString(), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 10, Brushes.LightGray);
            context.DrawText(lf, new Point(mid.X - lf.Width / 2, mid.Y - lf.Height / 2));
        }

        // 节点
        double r = NodeRadius(_graph.Nodes.Count) * (_grouped ? 0.6 : 1.0);
        // 端口号始终显示；仅极端海量节点(>200)时省略以防完全糊住
        bool drawNodeLabels = _graph.Nodes.Count <= 200;
        foreach (var n in _graph.Nodes)
        {
            if (!renderPos.TryGetValue(n.Id, out var v)) continue;
            var p = (Point)v;
            var fill = n.Kind switch
            {
                "ext" => new SolidColorBrush(Color.FromRgb(0x5A, 0x2E, 0x2E)),
                "port" => new SolidColorBrush(Color.FromRgb(0x2E, 0x5A, 0x4E)),
                _ => new SolidColorBrush(Color.FromRgb(0x2E, 0x4A, 0x5A)),
            };
            context.DrawEllipse(fill, new Pen(Brushes.WhiteSmoke, 1.2), p, r, r);
            if (drawNodeLabels)
                DrawLabel(context, n.Label, new Point(p.X, p.Y + r + 3), _grouped ? 11 : 12, Brushes.White);
        }
    }

    // ---------- 动画 ----------

    private void EnsureAnimation()
    {
        if (_animating) return;
        _animating = true;
        _animTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(33),
            DispatcherPriority.Render,
            (_, _) => AnimTick());
        _animTimer.Start();
    }

    private void AnimTick()
    {
        if (_target is null)
        {
            _animTimer?.Stop();
            _animating = false;
            return;
        }

        bool converged = true;
        foreach (var (id, t) in _target)
        {
            if (_current.TryGetValue(id, out var c))
            {
                var d = t - c;
                if (d.Length > 0.6)
                {
                    _current[id] = c + d * 0.18;
                    converged = false;
                }
                else
                {
                    _current[id] = t;
                }
            }
            else
            {
                _current[id] = t;
            }
        }
        foreach (var id in _current.Keys.Where(k => !_target.ContainsKey(k)).ToList())
            _current.Remove(id);

        InvalidateVisual();

        if (converged)
        {
            _animTimer?.Stop();
            _animating = false;
        }
    }

    // ---------- 普通布局（力导向） ----------

    private static Dictionary<string, Vector> ComputeLayout(TopologyGraph g, Size size)
    {
        var nodes = g.Nodes;
        int n = nodes.Count;
        var result = new Dictionary<string, Vector>(n);
        if (n == 0) return result;

        double margin = Math.Max(50, Math.Min(size.Width, size.Height) * 0.08);
        double availW = Math.Max(100, size.Width - margin * 2);
        double availH = Math.Max(100, size.Height - margin * 2);
        double cx = size.Width / 2, cy = size.Height / 2;

        double idealDist = Math.Clamp(Math.Sqrt(availW * availH / Math.Max(1, n)) * 1.7, 55, 240);
        double repulsion = Math.Max(2500, (availW * availH) / Math.Max(4, n) * 0.6);
        double springK = 0.035;
        int iterations = Math.Clamp(420 - n * 3, 130, 420);

        var pos = new Dictionary<string, Vector>(n);
        var vel = new Dictionary<string, Vector>(n);
        double radius = Math.Min(availW, availH) * 0.38;
        for (int i = 0; i < n; i++)
        {
            double ang = 2 * Math.PI * i / n - Math.PI / 2;
            pos[nodes[i].Id] = new Vector(cx + Math.Cos(ang) * radius, cy + Math.Sin(ang) * radius);
            vel[nodes[i].Id] = new Vector();
        }

        for (int iter = 0; iter < iterations; iter++)
        {
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    var a = nodes[i].Id;
                    var b = nodes[j].Id;
                    var d = pos[a] - pos[b];
                    double dist = Math.Max(16, d.Length);
                    var dir = d / dist;
                    double f = repulsion / (dist * dist);
                    vel[a] += dir * f;
                    vel[b] -= dir * f;
                }
            }
            foreach (var e in g.Edges)
            {
                if (!pos.ContainsKey(e.From) || !pos.ContainsKey(e.To)) continue;
                var d = pos[e.To] - pos[e.From];
                double dist = Math.Max(1, d.Length);
                var dir = d / dist;
                double f = (dist - idealDist) * springK;
                vel[e.From] += dir * f;
                vel[e.To] -= dir * f;
            }
            var center = new Vector(cx, cy);
            foreach (var nd in nodes)
                vel[nd.Id] += (center - pos[nd.Id]) * 0.0012;
            foreach (var nd in nodes)
            {
                var id = nd.Id;
                vel[id] *= 0.80;
                var np = pos[id] + vel[id];
                pos[id] = new Vector(
                    Math.Clamp(np.X, margin, size.Width - margin),
                    Math.Clamp(np.Y, margin, size.Height - margin));
            }
        }

        // 归一化 + scale-to-fit
        double minX = pos.Values.Min(p => p.X), maxX = pos.Values.Max(p => p.X);
        double minY = pos.Values.Min(p => p.Y), maxY = pos.Values.Max(p => p.Y);
        double bw = Math.Max(1, maxX - minX), bh = Math.Max(1, maxY - minY);
        double scale = Math.Min(availW / bw, availH / bh);
        scale = Math.Min(scale, 4.0);
        double offsetX = margin + (availW - bw * scale) / 2;
        double offsetY = margin + (availH - bh * scale) / 2;
        foreach (var nd in nodes)
        {
            var p = pos[nd.Id];
            result[nd.Id] = new Vector(
                (p.X - minX) * scale + offsetX,
                (p.Y - minY) * scale + offsetY);
        }
        return result;
    }

    // ---------- 分组布局（进程方框） ----------

    private static (Dictionary<string, Vector> Positions, Dictionary<string, Rect> Boxes) ComputeGroupLayout(TopologyGraph g, Size size)
    {
        var nodes = g.Nodes;
        var result = new Dictionary<string, Vector>();
        var groups = nodes.Where(n => n.GroupId is not null).GroupBy(n => n.GroupId!).ToList();
        var ungrouped = nodes.Where(n => n.GroupId is null).ToList();

        double margin = 70;
        double availW = Math.Max(120, size.Width - margin * 2);
        double availH = Math.Max(120, size.Height - margin * 2);
        double cx = size.Width / 2, cy = size.Height / 2;

        // 组间力导向（组质量 = 节点数）
        var groupCenter = new Dictionary<string, Vector>();
        var groupVel = new Dictionary<string, Vector>();
        int G = groups.Count;
        double radius = Math.Min(availW, availH) * 0.35;
        for (int i = 0; i < G; i++)
        {
            double ang = 2 * Math.PI * i / Math.Max(1, G) - Math.PI / 2;
            groupCenter[groups[i].Key] = new Vector(cx + Math.Cos(ang) * radius, cy + Math.Sin(ang) * radius);
            groupVel[groups[i].Key] = new Vector();
        }

        for (int iter = 0; iter < 250; iter++)
        {
            for (int i = 0; i < G; i++)
            {
                for (int j = i + 1; j < G; j++)
                {
                    var a = groups[i].Key;
                    var b = groups[j].Key;
                    var d = groupCenter[a] - groupCenter[b];
                    double dist = Math.Max(60, d.Length);
                    var dir = d / dist;
                    double mass = Math.Max(1, (groups[i].Count() + groups[j].Count()) / 2.0);
                    double f = 50000 * mass / (dist * dist);
                    groupVel[a] += dir * f;
                    groupVel[b] -= dir * f;
                }
            }
            var center = new Vector(cx, cy);
            foreach (var grp in groups)
                groupVel[grp.Key] += (center - groupCenter[grp.Key]) * 0.008;
            foreach (var grp in groups)
            {
                var id = grp.Key;
                groupVel[id] *= 0.82;
                var np = groupCenter[id] + groupVel[id];
                groupCenter[id] = new Vector(
                    Math.Clamp(np.X, margin + 80, size.Width - margin - 80),
                    Math.Clamp(np.Y, margin + 80, size.Height - margin - 80));
            }
        }

        // 组内布局：节点少用环形，多时用网格（网格更紧凑，避免单框过大被缩小）
        foreach (var grp in groups)
        {
            var list = grp.ToList();
            int n = list.Count;
            var c = groupCenter[grp.Key];
            if (n <= 12)
            {
                double rr = Math.Max(26, n * 30 / (2 * Math.PI));
                for (int i = 0; i < n; i++)
                {
                    double ang = 2 * Math.PI * i / Math.Max(1, n) - Math.PI / 2;
                    result[list[i].Id] = new Vector(c.X + Math.Cos(ang) * rr, c.Y + Math.Sin(ang) * rr);
                }
            }
            else
            {
                int cols = (int)Math.Ceiling(Math.Sqrt(n * 1.4));
                int rows = (int)Math.Ceiling((double)n / cols);
                for (int i = 0; i < n; i++)
                {
                    int r = i / cols, col = i % cols;
                    result[list[i].Id] = new Vector(
                        c.X - (cols - 1) * 18 + col * 36,
                        c.Y - (rows - 1) * 18 + r * 36);
                }
            }
        }

        // 无组节点（外网）放右侧
        if (ungrouped.Count > 0)
        {
            double ux = size.Width - margin, uy = size.Height / 2;
            for (int i = 0; i < ungrouped.Count; i++)
                result[ungrouped[i].Id] = new Vector(ux, uy + (i - (ungrouped.Count - 1) / 2.0) * 70);
        }
        var boxes = ComputeGroupBoxes(result, g);
        var groupKeys = groups.Select(x => x.Key).ToList();

        void ShiftGroup(string gid, Vector delta)
        {
            groupCenter[gid] += delta;
            var r = boxes[gid];
            boxes[gid] = new Rect(r.X + delta.X, r.Y + delta.Y, r.Width, r.Height);
            foreach (var nd in groups.First(x => x.Key == gid))
                result[nd.Id] += delta;
        }

        for (int pass = 0; pass < 3; pass++)
        {
            bool anyOverlap = false;
            for (int iter = 0; iter < 500; iter++)
            {
                anyOverlap = false;
                for (int i = 0; i < groupKeys.Count; i++)
                {
                    for (int j = i + 1; j < groupKeys.Count; j++)
                    {
                        var a = groupKeys[i];
                        var b = groupKeys[j];
                        var ra = boxes[a];
                        var rb = boxes[b];

                        // 包含检测：小框完全在大框内 → 沿最近边完全推出
                        bool aContainsB = ra.Left <= rb.Left && ra.Right >= rb.Right && ra.Top <= rb.Top && ra.Bottom >= rb.Bottom;
                        bool bContainsA = rb.Left <= ra.Left && rb.Right >= ra.Right && rb.Top <= ra.Top && rb.Bottom >= ra.Bottom;
                        if (aContainsB || bContainsA)
                        {
                            anyOverlap = true;
                            var inner = aContainsB ? b : a;
                            var outer = aContainsB ? a : b;
                            var ir = aContainsB ? rb : ra;
                            var or = aContainsB ? ra : rb;
                            // 选最近边，把小框完全推到该边外侧（加 10px 间隙）
                            double dLeft = ir.Center.X - or.Left;
                            double dRight = or.Right - ir.Center.X;
                            double dTop = ir.Center.Y - or.Top;
                            double dBottom = or.Bottom - ir.Center.Y;
                            double minD = Math.Min(Math.Min(dLeft, dRight), Math.Min(dTop, dBottom));
                            Vector innerDir;
                            double innerPush;
                            if (minD == dLeft) { innerDir = new Vector(-1, 0); innerPush = dLeft + ir.Width / 2 + 10; }
                            else if (minD == dRight) { innerDir = new Vector(1, 0); innerPush = dRight + ir.Width / 2 + 10; }
                            else if (minD == dTop) { innerDir = new Vector(0, -1); innerPush = dTop + ir.Height / 2 + 10; }
                            else { innerDir = new Vector(0, 1); innerPush = dBottom + ir.Height / 2 + 10; }
                            ShiftGroup(inner, innerDir * innerPush);
                            continue;
                        }

                        double overlapX = Math.Min(ra.Right, rb.Right) - Math.Max(ra.Left, rb.Left);
                        double overlapY = Math.Min(ra.Bottom, rb.Bottom) - Math.Max(ra.Top, rb.Top);
                        if (overlapX <= 0 || overlapY <= 0) continue;
                        anyOverlap = true;
                        Vector dir;
                        double push;
                        if (overlapX < overlapY)
                        {
                            dir = ra.Center.X < rb.Center.X ? new Vector(-1, 0) : new Vector(1, 0);
                            push = overlapX / 2 + 2;
                        }
                        else
                        {
                            dir = ra.Center.Y < rb.Center.Y ? new Vector(0, -1) : new Vector(0, 1);
                            push = overlapY / 2 + 2;
                        }
                        ShiftGroup(a, -dir * push);
                        ShiftGroup(b, dir * push);
                    }
                }
                if (!anyOverlap) break;
            }
            if (!anyOverlap) break;
            // 若仍有重叠：扩大间距重试（第二轮用更大的分离步长）
            // ShiftGroup 已移动；直接用当前 boxes 重扫（步长已够，重扫即可）
        }

        // 外网等无组节点与组框分离（沿最近边推出框外）
        if (ungrouped.Count > 0)
        {
            for (int iter = 0; iter < 100; iter++)
            {
                bool any = false;
                foreach (var nd in ungrouped)
                {
                    var p = result[nd.Id];
                    foreach (var box in boxes.Values)
                    {
                        if (p.X <= box.Left - 24 || p.X >= box.Right + 24 || p.Y <= box.Top - 24 || p.Y >= box.Bottom + 24)
                            continue;
                        any = true;
                        double dLeft = p.X - box.Left;
                        double dRight = box.Right - p.X;
                        double dTop = p.Y - box.Top;
                        double dBottom = box.Bottom - p.Y;
                        double minD = Math.Min(Math.Min(dLeft, dRight), Math.Min(dTop, dBottom));
                        Vector dir;
                        if (minD == dLeft) dir = new Vector(-1, 0);
                        else if (minD == dRight) dir = new Vector(1, 0);
                        else if (minD == dTop) dir = new Vector(0, -1);
                        else dir = new Vector(0, 1);
                        result[nd.Id] += dir * (minD + 24);
                        p = result[nd.Id];
                    }
                }
                if (!any) break;
            }
        }

        // 全部内容（含组框 padding）scale-to-fit
        double minX = result.Values.Min(p => p.X), maxX = result.Values.Max(p => p.X);
        double minY = result.Values.Min(p => p.Y), maxY = result.Values.Max(p => p.Y);
        foreach (var b in boxes.Values)
        {
            minX = Math.Min(minX, b.Left); maxX = Math.Max(maxX, b.Right);
            minY = Math.Min(minY, b.Top); maxY = Math.Max(maxY, b.Bottom);
        }
        double bw = Math.Max(1, maxX - minX), bh = Math.Max(1, maxY - minY);
        double scale = Math.Min(availW / bw, availH / bh);
        scale = Math.Min(scale, 2.5);
        double offsetX = margin + (availW - bw * scale) / 2 - minX * scale;
        double offsetY = margin + (availH - bh * scale) / 2 - minY * scale;
        var scaled = new Dictionary<string, Vector>();
        foreach (var (id, p) in result)
            scaled[id] = new Vector(p.X * scale + offsetX, p.Y * scale + offsetY);
        var scaledBoxes = new Dictionary<string, Rect>();
        foreach (var (k, b) in boxes)
            scaledBoxes[k] = new Rect(b.X * scale + offsetX, b.Y * scale + offsetY, b.Width * scale, b.Height * scale);
        return (scaled, scaledBoxes);
    }

    /// <summary>按当前节点位置计算每个组的方框（每帧调用，动画跟随）。</summary>
    private static Dictionary<string, Rect> ComputeGroupBoxes(Dictionary<string, Vector> pos, TopologyGraph g)
    {
        var boxes = new Dictionary<string, Rect>();
        foreach (var grp in g.Nodes.Where(n => n.GroupId is not null).GroupBy(n => n.GroupId!))
        {
            var members = grp.Select(n => n.Id).Where(pos.ContainsKey).ToList();
            if (members.Count == 0) continue;
            double minX = pos[members[0]].X, maxX = minX, minY = pos[members[0]].Y, maxY = minY;
            foreach (var id in members)
            {
                var p = pos[id];
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            double pad = 30;
            double w = Math.Max(90, (maxX - minX) + pad * 2);
            double h = Math.Max(60, (maxY - minY) + pad * 2 + 20);
            boxes[grp.Key] = new Rect(minX - pad, minY - pad - 20, w, h);
        }
        return boxes;
    }

    private static double NodeRadius(int nodeCount) =>
        Math.Clamp(26 - nodeCount * 0.18, 9, 26);

    /// <summary>绘制节点标签。</summary>
    private static void DrawLabel(DrawingContext context, string label, Point origin, double fontSize, IBrush brush)
    {
        var lines = label.Split('\n');
        double y = origin.Y;
        foreach (var line in lines)
        {
            var ft = new FormattedText(line, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, fontSize, brush);
            context.DrawText(ft, new Point(origin.X - ft.Width / 2, y));
            y += ft.Height + 1;
        }
    }

    private static void DrawArrow(DrawingContext context, Point from, Point to, IBrush brush)
    {
        var d = (Vector)(to - from);
        if (d.Length < 12) return;
        var dir = d / d.Length;
        var tip = (Point)((Vector)to - dir * 16);
        var perp = new Vector(-dir.Y, dir.X);
        var size = 7.0;
        var pen = new Pen(brush, 1.5);
        context.DrawLine(pen, tip, (Point)((Vector)tip - dir * size + perp * (size * 0.6)));
        context.DrawLine(pen, tip, (Point)((Vector)tip - dir * size - perp * (size * 0.6)));
    }
}
