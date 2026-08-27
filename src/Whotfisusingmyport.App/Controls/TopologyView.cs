using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.Controls;

/// <summary>
/// 拓扑图渲染：力导向布局（按节点数自适应）+ scale-to-fit 充分利用窗口空间
/// + 节点位置动画过渡（时间轴移动/播放时平滑迁移）。
/// 箭头边方向 = 发起方 → 监听方；边粗细 = 连接数。
/// </summary>
public sealed class TopologyView : Control
{
    private TopologyGraph? _graph;
    private Dictionary<string, Vector>? _target;        // 目标布局（力导向 + 归一化）
    private Dictionary<string, Vector> _current = new(); // 当前渲染位置（动画插值）
    private Size _layoutSize;
    private DispatcherTimer? _animTimer;
    private bool _animating;
    private Vector _lastCenter = new(0, 0);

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
            var hint = new FormattedText("（无数据）", CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.Gray);
            context.DrawText(hint, new Point(20, 20));
            return;
        }

        // 布局尺寸变化或首次 → 重算目标布局
        if (_target is null || _layoutSize != size)
        {
            _target = ComputeLayout(_graph, size);
            _layoutSize = size;
            _lastCenter = new Vector(size.Width / 2, size.Height / 2);
            // 新出现的节点从控件中心开始，向目标平滑移动
            foreach (var (id, pos) in _target)
            {
                if (!_current.ContainsKey(id))
                    _current[id] = _lastCenter;
            }
        }

        var renderPos = _current;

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
        double r = NodeRadius(_graph.Nodes.Count);
        foreach (var n in _graph.Nodes)
        {
            if (!renderPos.TryGetValue(n.Id, out var v)) continue;
            var p = (Point)v;
            var fill = n.Kind switch
            {
                "ext" => new SolidColorBrush(Color.FromRgb(0x5A, 0x2E, 0x2E)),
                "port" => new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x2E)),
                _ => new SolidColorBrush(Color.FromRgb(0x2E, 0x4A, 0x5A)),
            };
            context.DrawEllipse(fill, new Pen(Brushes.WhiteSmoke, 1.5), p, r, r);
            DrawLabel(context, n.Label, new Point(p.X, p.Y + r + 4), 12, Brushes.White);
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
        // 移除已消失的节点
        foreach (var id in _current.Keys.Where(k => !_target.ContainsKey(k)).ToList())
            _current.Remove(id);

        InvalidateVisual();

        if (converged)
        {
            _animTimer?.Stop();
            _animating = false;
        }
    }

    // ---------- 布局 ----------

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

        // 力导向参数按节点数自适应（节点多 → 理想距离小、斥力大、迭代少）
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
            // 互斥力（全对）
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
            // 弹簧（沿边，理想距离 = 理想间距）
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
            // 中心引力（很弱，防止散开）
            var center = new Vector(cx, cy);
            foreach (var nd in nodes)
                vel[nd.Id] += (center - pos[nd.Id]) * 0.0012;
            // 积分 + 阻尼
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

        // 归一化 + scale-to-fit：把布局包围盒缩放到可用区域，充分利用窗口
        double minX = pos.Values.Min(p => p.X), maxX = pos.Values.Max(p => p.X);
        double minY = pos.Values.Min(p => p.Y), maxY = pos.Values.Max(p => p.Y);
        double bw = Math.Max(1, maxX - minX), bh = Math.Max(1, maxY - minY);
        double scale = Math.Min(availW / bw, availH / bh);
        scale = Math.Min(scale, 4.0); // 图很小时不放大过头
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

    private static double NodeRadius(int nodeCount) =>
        Math.Clamp(26 - nodeCount * 0.18, 9, 26);

    /// <summary>绘制节点标签，支持 '\n' 多行（如"端口号 + 进程名"）。</summary>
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
