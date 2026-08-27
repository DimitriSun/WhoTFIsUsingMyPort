using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.Controls;

/// <summary>
/// 拓扑图渲染：力导向布局 + 箭头边（方向 = 发起方 → 监听方）+ 节点标签。
/// Avalonia 命中测试按边界进行，Control 无背景也能接收指针事件。
/// </summary>
public sealed class TopologyView : Control
{
    private TopologyGraph? _graph;
    private Dictionary<string, Vector>? _layout;
    private Size _layoutSize;

    public TopologyGraph? Graph
    {
        get => _graph;
        set { _graph = value; _layout = null; InvalidateVisual(); }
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
        if (_layout is null || _layoutSize != size) ComputeLayout(size);
        var layout = _layout!;

        // 边（先画，避免盖住节点）
        foreach (var e in _graph.Edges)
        {
            if (!layout.TryGetValue(e.From, out var v1) || !layout.TryGetValue(e.To, out var v2)) continue;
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
        foreach (var n in _graph.Nodes)
        {
            if (!layout.TryGetValue(n.Id, out var v)) continue;
            var p = (Point)v;
            double r = 16 + Math.Min(n.Weight, 24) * 0.8;
            var fill = n.Kind switch
            {
                "ext" => new SolidColorBrush(Color.FromRgb(0x5A, 0x2E, 0x2E)),
                "port" => new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x2E)),
                _ => new SolidColorBrush(Color.FromRgb(0x2E, 0x4A, 0x5A)),
            };
            context.DrawEllipse(fill, new Pen(Brushes.WhiteSmoke, 1.5), p, r, r);
            var tf = new FormattedText(n.Label, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
            context.DrawText(tf, new Point(p.X - tf.Width / 2, p.Y + r + 4));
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

    private void ComputeLayout(Size size)
    {
        var nodes = _graph!.Nodes;
        var pos = new Dictionary<string, Vector>();
        var vel = new Dictionary<string, Vector>();
        double cx = size.Width / 2, cy = size.Height / 2;
        int n = nodes.Count;
        double radius = Math.Min(size.Width, size.Height) * 0.32;
        for (int i = 0; i < n; i++)
        {
            double ang = 2 * Math.PI * i / Math.Max(1, n);
            pos[nodes[i].Id] = new Vector(cx + Math.Cos(ang) * radius, cy + Math.Sin(ang) * radius);
            vel[nodes[i].Id] = new Vector();
        }

        for (int iter = 0; iter < 160; iter++)
        {
            // 互斥力
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    var a = nodes[i].Id;
                    var b = nodes[j].Id;
                    var d = pos[a] - pos[b];
                    double dist = Math.Max(20, d.Length);
                    var dir = d / dist;
                    double f = 9000 / (dist * dist);
                    vel[a] += dir * f;
                    vel[b] -= dir * f;
                }
            }
            // 弹簧（沿边）
            foreach (var e in _graph.Edges)
            {
                if (!pos.ContainsKey(e.From) || !pos.ContainsKey(e.To)) continue;
                var d = pos[e.To] - pos[e.From];
                double dist = Math.Max(1, d.Length);
                var dir = d / dist;
                double f = (dist - 110) * 0.02;
                vel[e.From] += dir * f;
                vel[e.To] -= dir * f;
            }
            // 中心引力
            var center = new Vector(cx, cy);
            foreach (var nd in nodes)
                vel[nd.Id] += (center - pos[nd.Id]) * 0.002;
            // 积分 + 阻尼
            foreach (var nd in nodes)
            {
                var id = nd.Id;
                vel[id] *= 0.82;
                var np = pos[id] + vel[id];
                pos[id] = new Vector(
                    Math.Clamp(np.X, 40, size.Width - 40),
                    Math.Clamp(np.Y, 40, size.Height - 40));
            }
        }
        _layout = pos;
        _layoutSize = size;
    }
}
