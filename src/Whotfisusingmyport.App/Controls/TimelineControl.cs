using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Whotfisusingmyport.Core.Replay;

namespace Whotfisusingmyport.App.Controls;

/// <summary>
/// 回放时间轴：MD3 冷色调扁平样式 + 主题自适应 + 悬停时间预览 + 事件标记 + 播放头。
/// 复用画笔避免每帧分配。
/// </summary>
public sealed class TimelineControl : Control
{
    private bool _dragging;
    private double _duration = 60;
    private double _position;
    private double? _hoverX;
    private DateTime _startTime = DateTime.Now;
    private IReadOnlyList<TimelineMarker>? _markers;

    // 缓存画笔（仅在主题切换时重建 — 石墨炭灰 + 普鲁士钢蓝）
    private bool _cachedDark = true;
    private IBrush _trackBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x32, 0x38));
    private IBrush _progressBrush = new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0xD9));
    private IPen _tickPen = new Pen(new SolidColorBrush(Color.FromRgb(0x45, 0x4B, 0x54)), 1);
    private IBrush _labelBrush = new SolidColorBrush(Color.FromRgb(0xA0, 0xA6, 0xB0));
    private IPen _markerPen = new Pen(new SolidColorBrush(Color.FromRgb(0xD4, 0xA3, 0x59)), 2);
    private IPen _playheadPen = new Pen(new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0xD9)), 2);
    private IBrush _playheadBrush = new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0xD9));
    private IPen _hoverPen = new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0xA0, 0xA6, 0xB0)), 1);

    public TimelineControl()
    {
        Focusable = true;
        ActualThemeVariantChanged += (_, _) => { UpdateThemeBrushes(); InvalidateVisual(); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateThemeBrushes();
    }

    private void UpdateThemeBrushes()
    {
        bool isDark = ActualThemeVariant != ThemeVariant.Light;
        if (isDark == _cachedDark) return;
        _cachedDark = isDark;
        if (isDark)
        {
            _trackBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x32, 0x38));
            _progressBrush = new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0xD9));
            _tickPen = new Pen(new SolidColorBrush(Color.FromRgb(0x45, 0x4B, 0x54)), 1);
            _labelBrush = new SolidColorBrush(Color.FromRgb(0xA0, 0xA6, 0xB0));
            _markerPen = new Pen(new SolidColorBrush(Color.FromRgb(0xD4, 0xA3, 0x59)), 2);
            _playheadPen = new Pen(new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0xD9)), 2);
            _playheadBrush = new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0xD9));
            _hoverPen = new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0xA0, 0xA6, 0xB0)), 1);
        }
        else
        {
            _trackBrush = new SolidColorBrush(Color.FromRgb(0xD6, 0xD9, 0xDF));
            _progressBrush = new SolidColorBrush(Color.FromRgb(0x2B, 0x5B, 0x8C));
            _tickPen = new Pen(new SolidColorBrush(Color.FromRgb(0xB8, 0xBE, 0xC8)), 1);
            _labelBrush = new SolidColorBrush(Color.FromRgb(0x52, 0x58, 0x64));
            _markerPen = new Pen(new SolidColorBrush(Color.FromRgb(0xA6, 0x6D, 0x1F)), 2);
            _playheadPen = new Pen(new SolidColorBrush(Color.FromRgb(0x2B, 0x5B, 0x8C)), 2);
            _playheadBrush = new SolidColorBrush(Color.FromRgb(0x2B, 0x5B, 0x8C));
            _hoverPen = new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0x52, 0x58, 0x64)), 1);
        }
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
        if (w <= 8 || h <= 8) return;

        double trackY = h * 0.5;
        double px = Position / Duration * w;

        // 轨道底色 + 已播放进度条
        context.DrawRectangle(_trackBrush, null, new Rect(0, trackY - 2, w, 4), 2, 2);
        if (px > 0)
            context.DrawRectangle(_progressBrush, null, new Rect(0, trackY - 2, px, 4), 2, 2);

        // 自适应刻度
        int step = 5;
        while (w / (Duration / step) < 56) step *= 2;
        for (double s = 0; s <= Duration; s += step)
        {
            double x = s / Duration * w;
            context.DrawLine(_tickPen, new Point(x, trackY + 6), new Point(x, trackY + 11));
            var ft = new FormattedText(FormatTime(s), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 10, _labelBrush);
            double lx = Math.Clamp(x - ft.Width / 2, 0, Math.Max(0, w - ft.Width));
            context.DrawText(ft, new Point(lx, trackY + 13));
        }

        // 事件标记（连接突增）
        if (_markers is not null)
        {
            foreach (var m in _markers)
            {
                double s = (m.Ts - _startTime).TotalSeconds;
                if (s < 0 || s > Duration) continue;
                double x = s / Duration * w;
                double barH = Math.Min(16, 5 + m.Connects * 1.2);
                context.DrawLine(_markerPen, new Point(x, trackY - 4 - barH), new Point(x, trackY - 4));
            }
        }

        // 悬停预览线与时间
        if (_hoverX is { } hx && hx >= 0 && hx <= w)
        {
            context.DrawLine(_hoverPen, new Point(hx, 2), new Point(hx, trackY + 8));
            double hs = hx / w * Duration;
            var hft = new FormattedText(FormatTime(hs), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 10, _labelBrush);
            double tx = Math.Clamp(hx + 6, 2, Math.Max(2, w - hft.Width - 2));
            context.DrawText(hft, new Point(tx, 2));
        }

        // 播放头
        context.DrawLine(_playheadPen, new Point(px, 2), new Point(px, h - 2));
        context.DrawEllipse(_playheadBrush, null, new Point(px, trackY), 5, 5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _dragging = true;
        e.Pointer.Capture(this);
        Focus();
        SeekTo(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        _hoverX = e.GetPosition(this).X;
        if (_dragging) SeekTo(e);
        else InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hoverX = null;
        InvalidateVisual();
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
