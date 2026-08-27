using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Whotfisusingmyport.Core.Replay;

namespace Whotfisusingmyport.App.Controls;

/// <summary>
/// 回放时间轴：轨道 + 刻度 + 事件标记 + 播放头，支持点击/拖拽 seek 和 ←/→ 键盘微调。
/// Avalonia 命中测试按边界进行，Control 无背景也能接收指针事件。
/// </summary>
public sealed class TimelineControl : Control
{
    private bool _dragging;
    private double _duration = 60;
    private double _position;
    private DateTime _startTime = DateTime.Now;
    private IReadOnlyList<TimelineMarker>? _markers;

    public TimelineControl()
    {
        Focusable = true;
    }

    public double Duration
    {
        get => _duration;
        set { _duration = Math.Max(1, value); InvalidateVisual(); }
    }

    public double Position
    {
        get => _position;
        set { _position = Math.Clamp(value, 0, _duration); InvalidateVisual(); }
    }

    public DateTime StartTime
    {
        get => _startTime;
        set { _startTime = value; InvalidateVisual(); }
    }

    public IReadOnlyList<TimelineMarker>? Markers
    {
        get => _markers;
        set { _markers = value; InvalidateVisual(); }
    }

    /// <summary>用户拖拽/点击时间轴时触发，参数为秒。</summary>
    public event EventHandler<double>? SeekRequested;

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0) return;

        var trackBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
        var tickBrush = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77));

        // 轨道
        context.DrawRectangle(trackBrush, null, new Rect(0, h / 2 - 4, w, 8));

        // 刻度（自适应步长）
        int step = 10;
        while (w / (Duration / step) < 40) step *= 2;
        var tickPen = new Pen(tickBrush, 1);
        for (double s = 0; s <= Duration; s += step)
        {
            double x = s / Duration * w;
            context.DrawLine(tickPen, new Point(x, h / 2 - 12), new Point(x, h / 2 + 12));
            var ft = new FormattedText(FormatTime(s), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 10, Brushes.Gray);
            context.DrawText(ft, new Point(x - ft.Width / 2, h / 2 + 14));
        }

        // 事件标记（连接突增）
        if (_markers is not null)
        {
            var markerPen = new Pen(Brushes.OrangeRed, 2);
            foreach (var m in _markers)
            {
                double s = (m.Ts - _startTime).TotalSeconds;
                if (s < 0 || s > Duration) continue;
                double x = s / Duration * w;
                context.DrawLine(markerPen, new Point(x, 0), new Point(x, h / 2 - 12));
            }
        }

        // 播放头
        double px = Position / Duration * w;
        context.DrawLine(new Pen(Brushes.Red, 2), new Point(px, 0), new Point(px, h));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _dragging = true;
        e.Pointer.Capture(this);
        SeekTo(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging) SeekTo(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? 5.0 : 1.0;
        var pos = Position;
        switch (e.Key)
        {
            case Key.Left:
                pos -= step;
                e.Handled = true;
                break;
            case Key.Right:
                pos += step;
                e.Handled = true;
                break;
            case Key.Home:
                pos = 0;
                e.Handled = true;
                break;
            case Key.End:
                pos = Duration;
                e.Handled = true;
                break;
        }
        if (e.Handled)
        {
            Position = Math.Clamp(pos, 0, Duration);
            SeekRequested?.Invoke(this, Position);
        }
    }

    private void SeekTo(PointerEventArgs e)
    {
        var x = e.GetPosition(this).X;
        var pos = Math.Clamp(x / Math.Max(1, Bounds.Width) * Duration, 0, Duration);
        Position = pos;
        SeekRequested?.Invoke(this, pos);
    }

    private static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }
}
