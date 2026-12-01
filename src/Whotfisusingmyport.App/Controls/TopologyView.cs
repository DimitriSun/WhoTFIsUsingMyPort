using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.Threading;
using SkiaSharp;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.Controls;

/// <summary>
/// 高性能 SkiaSharp 交互式拓扑画布（60fps，支持数百端口零卡顿渲染）：
/// - 后台异步布局计算 + 180ms 缓动过渡 + 视口裁剪 + 边路径合批 + 屏幕空间标签防重叠
/// - MD3 Cool Tonal + Windows Metro 扁平美学（浅色/深色主题自动适配与手动切换）
/// - 滚轮定点缩放、拖拽平移/拖节点、点击选中 1-hop 高亮、点击组标题折叠/展开、双击跳转、PNG 离线导出
/// </summary>
public sealed class TopologyView : Control
{
    public static readonly StyledProperty<TopologyGraph?> GraphProperty =
        AvaloniaProperty.Register<TopologyView, TopologyGraph?>(nameof(Graph));

    public static readonly StyledProperty<TopologyLayoutMode> LayoutModeProperty =
        AvaloniaProperty.Register<TopologyView, TopologyLayoutMode>(nameof(LayoutMode), TopologyLayoutMode.Layered);

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<TopologyView, bool>(nameof(IsDarkTheme), true);

    public static readonly StyledProperty<string?> SearchQueryProperty =
        AvaloniaProperty.Register<TopologyView, string?>(nameof(SearchQuery));

    private const float MinZoom = 0.15f;
    private const float MaxZoom = 5.0f;
    private const double AnimDurationMs = 180.0;

    private readonly object _drawLock = new();
    private readonly SkiaTopologyRenderer _renderer = new();

    private readonly HashSet<string> _collapsedGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TopoNode> _nodeById = new(StringComparer.Ordinal);
    private Dictionary<string, SKPoint> _currentPositions = new(StringComparer.Ordinal);
    private Dictionary<string, SKPoint> _animStartPositions = new(StringComparer.Ordinal);
    private Dictionary<string, SKPoint> _targetPositions = new(StringComparer.Ordinal);
    private Dictionary<string, SKRect> _currentGroupBoxes = new(StringComparer.Ordinal);
    private Dictionary<string, SKRect> _animStartGroupBoxes = new(StringComparer.Ordinal);
    private Dictionary<string, SKRect> _targetGroupBoxes = new(StringComparer.Ordinal);
    private Dictionary<string, string> _groupLabels = new(StringComparer.Ordinal);
    private Dictionary<string, int> _groupChildCounts = new(StringComparer.Ordinal);
    private SKRect _contentBounds = new(-200f, -150f, 200f, 150f);
    private float _nodeRadius = 16f;

    // 相机（屏幕坐标 = 世界坐标 * _zoom + (_panX, _panY)）
    private float _zoom = 1.0f;
    private float _panX;
    private float _panY;
    private bool _hasInitialFit;
    private bool _pendingFitOnSize;

    // 异步布局取消与版本防抖
    private CancellationTokenSource? _layoutCts;
    private int _layoutVersion;
    private HashSet<string> _previousNodeIds = new(StringComparer.Ordinal);

    // 平滑插值动画
    private DispatcherTimer? _animTimer;
    private long _animStartTimestamp;
    private bool _isAnimating;

    // 交互状态
    private enum DragMode { None, Pan, Node, GroupHeaderClick }
    private DragMode _dragMode;
    private Point _pressScreenPos;
    private Point _lastPointerPos;
    private bool _hasDragged;
    private string? _draggedNodeId;
    private string? _clickedGroupId;
    private string? _hoveredNodeId;
    private string? _hoveredGroupId;
    private SKPoint _hoverScreenPos;
    private string? _pendingFocusNodeId;

    private Cursor? _handCursor;
    private Cursor? _arrowCursor;

    public TopologyView()
    {
        ClipToBounds = true;
        Focusable = true;
        IsHitTestVisible = true;
    }

    public TopologyGraph? Graph
    {
        get => GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    public TopologyLayoutMode LayoutMode
    {
        get => GetValue(LayoutModeProperty);
        set => SetValue(LayoutModeProperty, value);
    }

    public bool IsDarkTheme
    {
        get => GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public string? SearchQuery
    {
        get => GetValue(SearchQueryProperty);
        set => SetValue(SearchQueryProperty, value);
    }

    public TopoNode? SelectedNode { get; private set; }

    public event EventHandler<TopoNode?>? NodeSelected;
    public event EventHandler<TopoNode>? NodeDoubleClicked;

    // =========================================================================
    // Public Controls & Phase 2 Export Hook
    // =========================================================================

    public void ZoomIn() => ZoomAtScreenPoint(1.25f, new SKPoint((float)Bounds.Width * 0.5f, (float)Bounds.Height * 0.5f));

    public void ZoomOut() => ZoomAtScreenPoint(0.8f, new SKPoint((float)Bounds.Width * 0.5f, (float)Bounds.Height * 0.5f));

    public void FitToView()
    {
        float vw = (float)Bounds.Width;
        float vh = (float)Bounds.Height;
        if (vw < 40f || vh < 40f)
        {
            _pendingFitOnSize = true;
            return;
        }

        _pendingFitOnSize = false;
        var (panX, panY, zoom) = ComputeFitCamera(_contentBounds, vw, vh, padding: 36f);
        _panX = panX;
        _panY = panY;
        _zoom = zoom;
        _hasInitialFit = true;
        InvalidateVisual();
    }

    public void ResetCollapsedGroups()
    {
        if (_collapsedGroups.Count == 0) return;
        _collapsedGroups.Clear();
        ScheduleLayout(fitOnComplete: false);
    }

    public void FocusNode(string nodeIdOrPortOrProcess)
    {
        var graph = Graph;
        if (graph is null || string.IsNullOrWhiteSpace(nodeIdOrPortOrProcess))
            return;

        var query = nodeIdOrPortOrProcess.Trim();
        TopoNode? target = null;

        // 1. 精确 ID 匹配
        if (_nodeById.TryGetValue(query, out var exact))
        {
            target = exact;
        }
        else
        {
            // 2. 端口精确匹配 / 标签 / 进程名 / 路径子串匹配
            foreach (var n in graph.Nodes)
            {
                if (n.Port.HasValue && string.Equals(n.Port.Value.ToString(CultureInfo.InvariantCulture), query, StringComparison.Ordinal))
                {
                    target = n;
                    break;
                }
                if (string.Equals(n.Label, query, StringComparison.OrdinalIgnoreCase))
                {
                    target = n;
                    break;
                }
            }

            if (target is null)
            {
                foreach (var n in graph.Nodes)
                {
                    if (MatchesQuery(n, query))
                    {
                        target = n;
                        break;
                    }
                }
            }
        }

        if (target is null) return;

        // 若目标节点在折叠组内，先自动展开该组再聚焦
        if (target.GroupId is { } gid && _collapsedGroups.Remove(gid))
        {
            _pendingFocusNodeId = target.Id;
            ScheduleLayout(fitOnComplete: false);
            return;
        }

        FocusResolvedNode(target);
    }

    public void FocusFirstSearchMatch()
    {
        var graph = Graph;
        var query = SearchQuery?.Trim();
        if (graph is null || string.IsNullOrEmpty(query)) return;

        foreach (var n in graph.Nodes)
        {
            if (MatchesQuery(n, query))
            {
                FocusNode(n.Id);
                return;
            }
        }
    }

    /// <summary>Phase 2 导出钩子：将当前拓扑图按当前主题离线渲染为高分辨率 PNG。</summary>
    public bool ExportPng(string filePath, int width = 2560, int height = 1440)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;

        try
        {
            var snapshot = PrepareExportSnapshot(width, height);
            if (snapshot is null) return false;

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            lock (_drawLock)
            {
                _renderer.DrawScene(canvas, snapshot);
            }

            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            if (data is null) return false;

            using var fs = File.Open(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
            data.SaveTo(fs);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Phase 2 导出钩子：将当前拓扑图按当前主题离线导出为可无损缩放的 SVG 矢量图。</summary>
    public bool ExportSvg(string filePath, int width = 1920, int height = 1080)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;

        try
        {
            var snapshot = PrepareExportSnapshot(width, height);
            if (snapshot is null) return false;

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using var fs = File.Open(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
            using (var svgCanvas = SKSvgCanvas.Create(SKRect.Create(width, height), fs))
            {
                lock (_drawLock)
                {
                    _renderer.DrawScene(svgCanvas, snapshot);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private RenderSnapshot? PrepareExportSnapshot(int width, int height)
    {
        var graph = Graph;
        if (graph is null || graph.Nodes.Count == 0 || width <= 0 || height <= 0)
            return null;

        if (_currentPositions.Count == 0)
        {
            var syncResult = TopologyLayoutEngine.Compute(graph, LayoutMode, _collapsedGroups, null, CancellationToken.None);
            _currentPositions = new Dictionary<string, SKPoint>(syncResult.NodePositions, StringComparer.Ordinal);
            _targetPositions = new Dictionary<string, SKPoint>(syncResult.NodePositions, StringComparer.Ordinal);
            _currentGroupBoxes = new Dictionary<string, SKRect>(syncResult.GroupBoxes, StringComparer.Ordinal);
            _targetGroupBoxes = new Dictionary<string, SKRect>(syncResult.GroupBoxes, StringComparer.Ordinal);
            _groupLabels = syncResult.GroupLabels;
            _groupChildCounts = syncResult.GroupChildCounts;
            _contentBounds = syncResult.ContentBounds;
            _nodeRadius = syncResult.NodeRadius;
        }

        var (panX, panY, zoom) = ComputeFitCamera(_contentBounds, width, height, padding: 56f);
        return BuildRenderSnapshot(
            width, height, panX, panY, zoom,
            includeHoverTooltip: false);
    }

    // =========================================================================
    // Lifecycle & Property Changes
    // =========================================================================

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SyncThemeVariant();
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        Localization.Instance.LanguageChanged += OnLanguageChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        Localization.Instance.LanguageChanged -= OnLanguageChanged;

        CancelPendingLayout();
        StopAnimation();
        lock (_drawLock)
        {
            _renderer.DisposeResources();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_pendingFitOnSize && e.NewSize.Width >= 40 && e.NewSize.Height >= 40)
            FitToView();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == GraphProperty)
        {
            OnGraphChanged(change.GetNewValue<TopologyGraph?>());
        }
        else if (change.Property == LayoutModeProperty)
        {
            ScheduleLayout(fitOnComplete: true);
        }
        else if (change.Property == IsDarkThemeProperty || change.Property == SearchQueryProperty)
        {
            InvalidateVisual();
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        SyncThemeVariant();
    }

    private void SyncThemeVariant()
    {
        bool detectedDark = ActualThemeVariant == ThemeVariant.Dark;
        SetCurrentValue(IsDarkThemeProperty, detectedDark);
        InvalidateVisual();
    }

    private void OnLanguageChanged()
    {
        Dispatcher.UIThread.Post(InvalidateVisual);
    }

    private void OnGraphChanged(TopologyGraph? graph)
    {
        _nodeById.Clear();
        _hoveredNodeId = null;
        _hoveredGroupId = null;

        if (graph is null || graph.Nodes.Count == 0)
        {
            CancelPendingLayout();
            StopAnimation();
            _currentPositions.Clear();
            _targetPositions.Clear();
            _currentGroupBoxes.Clear();
            _targetGroupBoxes.Clear();
            _groupLabels.Clear();
            _groupChildCounts.Clear();
            _previousNodeIds.Clear();
            _hasInitialFit = false;
            SetSelectedNodeInternal(null);
            InvalidateVisual();
            return;
        }

        var newIds = new HashSet<string>(graph.Nodes.Count, StringComparer.Ordinal);
        foreach (var n in graph.Nodes)
        {
            _nodeById[n.Id] = n;
            newIds.Add(n.Id);
        }

        // 若选中节点已从图中消失则清除选中；否则更新为最新节点实例
        if (SelectedNode is not null)
        {
            if (_nodeById.TryGetValue(SelectedNode.Id, out var refreshed))
                SelectedNode = refreshed;
            else
                SetSelectedNodeInternal(null);
        }

        // 判断图结构是否发生根本切换（例如切换了聚合维度），若是则自动 FitToView；
        // 若是回放帧推进或实时刷新（大部分节点重叠），则保留用户当前的缩放和平移！
        bool topologyChangedSignificantly = !_hasInitialFit || _previousNodeIds.Count == 0;
        if (!topologyChangedSignificantly)
        {
            int overlap = 0;
            foreach (var id in newIds)
            {
                if (_previousNodeIds.Contains(id)) overlap++;
            }
            double ratio = (double)overlap / Math.Max(1, Math.Max(newIds.Count, _previousNodeIds.Count));
            if (ratio < 0.20)
                topologyChangedSignificantly = true;
        }

        _previousNodeIds = newIds;
        ScheduleLayout(fitOnComplete: topologyChangedSignificantly);
    }

    // =========================================================================
    // Background Layout & Smooth Interpolation
    // =========================================================================

    private void CancelPendingLayout()
    {
        try
        {
            _layoutCts?.Cancel();
            _layoutCts?.Dispose();
        }
        catch
        {
            // ignore disposal race
        }
        _layoutCts = null;
    }

    private void ScheduleLayout(bool fitOnComplete)
    {
        var graph = Graph;
        if (graph is null || graph.Nodes.Count == 0) return;

        CancelPendingLayout();
        var cts = new CancellationTokenSource();
        _layoutCts = cts;
        int version = ++_layoutVersion;

        var mode = LayoutMode;
        var collapsedCopy = _collapsedGroups.Count > 0
            ? new HashSet<string>(_collapsedGroups, StringComparer.Ordinal)
            : null;
        var prevPositionsCopy = _currentPositions.Count > 0
            ? new Dictionary<string, SKPoint>(_currentPositions, StringComparer.Ordinal)
            : null;
        var token = cts.Token;

        _ = Task.Run(() =>
        {
            try
            {
                var result = TopologyLayoutEngine.Compute(graph, mode, collapsedCopy, prevPositionsCopy, token);
                if (token.IsCancellationRequested) return;

                Dispatcher.UIThread.Post(() =>
                {
                    if (version != _layoutVersion || token.IsCancellationRequested) return;
                    ApplyLayoutResult(result, fitOnComplete);
                }, DispatcherPriority.Render);
            }
            catch (OperationCanceledException)
            {
                // 正常取消（快速拖动时间轴或连续切换模式）
            }
        }, token);
    }

    private void ApplyLayoutResult(TopologyLayoutResult result, bool fitOnComplete)
    {
        _groupLabels = result.GroupLabels;
        _groupChildCounts = result.GroupChildCounts;
        _contentBounds = result.ContentBounds;
        _nodeRadius = result.NodeRadius;

        bool canAnimate = !fitOnComplete &&
                          _currentPositions.Count > 0 &&
                          result.NodePositions.Count <= 250;

        if (!canAnimate)
        {
            StopAnimation();
            _currentPositions = new Dictionary<string, SKPoint>(result.NodePositions, StringComparer.Ordinal);
            _targetPositions = new Dictionary<string, SKPoint>(result.NodePositions, StringComparer.Ordinal);
            _currentGroupBoxes = new Dictionary<string, SKRect>(result.GroupBoxes, StringComparer.Ordinal);
            _targetGroupBoxes = new Dictionary<string, SKRect>(result.GroupBoxes, StringComparer.Ordinal);
        }
        else
        {
            _animStartPositions = new Dictionary<string, SKPoint>(result.NodePositions.Count, StringComparer.Ordinal);
            foreach (var (id, targetPt) in result.NodePositions)
            {
                _animStartPositions[id] = _currentPositions.TryGetValue(id, out var cur) ? cur : targetPt;
            }
            _targetPositions = new Dictionary<string, SKPoint>(result.NodePositions, StringComparer.Ordinal);

            _animStartGroupBoxes = new Dictionary<string, SKRect>(result.GroupBoxes.Count, StringComparer.Ordinal);
            foreach (var (gid, targetBox) in result.GroupBoxes)
            {
                _animStartGroupBoxes[gid] = _currentGroupBoxes.TryGetValue(gid, out var cur) ? cur : targetBox;
            }
            _targetGroupBoxes = new Dictionary<string, SKRect>(result.GroupBoxes, StringComparer.Ordinal);

            StartAnimation();
        }

        if (fitOnComplete || !_hasInitialFit)
            FitToView();

        if (_pendingFocusNodeId is { } focusId)
        {
            _pendingFocusNodeId = null;
            if (_nodeById.TryGetValue(focusId, out var targetNode))
                FocusResolvedNode(targetNode);
        }

        InvalidateVisual();
    }

    private void StartAnimation()
    {
        _animStartTimestamp = Stopwatch.GetTimestamp();
        if (_isAnimating) return;

        _isAnimating = true;
        _animTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(16),
            DispatcherPriority.Render,
            (_, _) => OnAnimTick());
        _animTimer.Start();
    }

    private void StopAnimation()
    {
        _isAnimating = false;
        _animTimer?.Stop();
    }

    private void OnAnimTick()
    {
        if (!_isAnimating) return;

        double elapsedMs = (Stopwatch.GetTimestamp() - _animStartTimestamp) * 1000.0 / Stopwatch.Frequency;
        double t = Math.Clamp(elapsedMs / AnimDurationMs, 0.0, 1.0);
        // Cubic ease-out
        double inv = 1.0 - t;
        float ease = (float)(1.0 - inv * inv * inv);

        if (t >= 1.0)
        {
            _currentPositions = new Dictionary<string, SKPoint>(_targetPositions, StringComparer.Ordinal);
            _currentGroupBoxes = new Dictionary<string, SKRect>(_targetGroupBoxes, StringComparer.Ordinal);
            StopAnimation();
        }
        else
        {
            var nextPos = new Dictionary<string, SKPoint>(_targetPositions.Count, StringComparer.Ordinal);
            foreach (var (id, target) in _targetPositions)
            {
                if (_animStartPositions.TryGetValue(id, out var start))
                {
                    nextPos[id] = new SKPoint(
                        start.X + (target.X - start.X) * ease,
                        start.Y + (target.Y - start.Y) * ease);
                }
                else
                {
                    nextPos[id] = target;
                }
            }
            _currentPositions = nextPos;

            var nextBoxes = new Dictionary<string, SKRect>(_targetGroupBoxes.Count, StringComparer.Ordinal);
            foreach (var (gid, target) in _targetGroupBoxes)
            {
                if (_animStartGroupBoxes.TryGetValue(gid, out var start))
                {
                    nextBoxes[gid] = new SKRect(
                        start.Left + (target.Left - start.Left) * ease,
                        start.Top + (target.Top - start.Top) * ease,
                        start.Right + (target.Right - start.Right) * ease,
                        start.Bottom + (target.Bottom - start.Bottom) * ease);
                }
                else
                {
                    nextBoxes[gid] = target;
                }
            }
            _currentGroupBoxes = nextBoxes;
        }

        InvalidateVisual();
    }

    // =========================================================================
    // Pointer Interaction (Zoom, Pan, Drag Node, Collapse Group, Select, Hover)
    // =========================================================================

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Math.Abs(e.Delta.Y) < 1e-6) return;

        var pos = e.GetPosition(this);
        float factor = e.Delta.Y > 0 ? 1.16f : (1f / 1.16f);
        ZoomAtScreenPoint(factor, new SKPoint((float)pos.X, (float)pos.Y));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var pos = point.Position;
        _pressScreenPos = pos;
        _lastPointerPos = pos;
        _hasDragged = false;

        if (point.Properties.IsMiddleButtonPressed)
        {
            _dragMode = DragMode.Pan;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed) return;

        var worldPt = ScreenToWorld(pos);
        var hitNode = HitTestNode(worldPt);

        if (e.ClickCount >= 2)
        {
            if (hitNode is not null)
            {
                SetSelectedNodeInternal(hitNode);
                NodeDoubleClicked?.Invoke(this, hitNode);
                InvalidateVisual();
            }
            else if (HitTestGroupHeader(worldPt) is null)
            {
                FitToView();
            }
            _dragMode = DragMode.None;
            e.Handled = true;
            return;
        }

        if (hitNode is not null)
        {
            _dragMode = DragMode.Node;
            _draggedNodeId = hitNode.Id;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (HitTestGroupHeader(worldPt) is { } gid)
        {
            _dragMode = DragMode.GroupHeaderClick;
            _clickedGroupId = gid;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        _dragMode = DragMode.Pan;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        var dx = pos.X - _lastPointerPos.X;
        var dy = pos.Y - _lastPointerPos.Y;
        _lastPointerPos = pos;

        if (_dragMode == DragMode.Pan)
        {
            if (!_hasDragged && DistanceSquared(pos, _pressScreenPos) > 16.0)
                _hasDragged = true;

            _panX += (float)dx;
            _panY += (float)dy;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_dragMode == DragMode.Node && _draggedNodeId is not null)
        {
            if (!_hasDragged && DistanceSquared(pos, _pressScreenPos) > 16.0)
            {
                _hasDragged = true;
                StopAnimation();
            }

            if (_hasDragged)
            {
                var wp = ScreenToWorld(pos);
                _currentPositions[_draggedNodeId] = wp;
                _targetPositions[_draggedNodeId] = wp;
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }

        if (_dragMode == DragMode.GroupHeaderClick)
        {
            if (!_hasDragged && DistanceSquared(pos, _pressScreenPos) > 25.0)
                _hasDragged = true;
            return;
        }

        // Hover 命中检测
        var worldPt = ScreenToWorld(pos);
        var hoveredNode = HitTestNode(worldPt);
        string? newHoveredNodeId = hoveredNode?.Id;
        string? newHoveredGroupId = newHoveredNodeId is null ? HitTestGroupHeader(worldPt) : null;

        bool changed = newHoveredNodeId != _hoveredNodeId || newHoveredGroupId != _hoveredGroupId;
        _hoveredNodeId = newHoveredNodeId;
        _hoveredGroupId = newHoveredGroupId;
        _hoverScreenPos = new SKPoint((float)pos.X, (float)pos.Y);

        UpdateHoverCursor(newHoveredNodeId is not null || newHoveredGroupId is not null);

        if (changed || newHoveredNodeId is not null || newHoveredGroupId is not null)
            InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragMode == DragMode.None) return;

        e.Pointer.Capture(null);

        if (!_hasDragged)
        {
            switch (_dragMode)
            {
                case DragMode.Node when _draggedNodeId is not null:
                    _nodeById.TryGetValue(_draggedNodeId, out var node);
                    SetSelectedNodeInternal(node);
                    InvalidateVisual();
                    break;

                case DragMode.GroupHeaderClick when _clickedGroupId is not null:
                    if (!_collapsedGroups.Add(_clickedGroupId))
                        _collapsedGroups.Remove(_clickedGroupId);
                    ScheduleLayout(fitOnComplete: false);
                    break;

                case DragMode.Pan:
                    if (SelectedNode is not null)
                    {
                        SetSelectedNodeInternal(null);
                        InvalidateVisual();
                    }
                    break;
            }
        }

        _dragMode = DragMode.None;
        _draggedNodeId = null;
        _clickedGroupId = null;
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoveredNodeId is not null || _hoveredGroupId is not null)
        {
            _hoveredNodeId = null;
            _hoveredGroupId = null;
            UpdateHoverCursor(false);
            InvalidateVisual();
        }
    }

    private void UpdateHoverCursor(bool interactive)
    {
        _handCursor ??= new Cursor(StandardCursorType.Hand);
        _arrowCursor ??= new Cursor(StandardCursorType.Arrow);
        var desired = interactive ? _handCursor : _arrowCursor;
        if (Cursor != desired)
            Cursor = desired;
    }

    private void SetSelectedNodeInternal(TopoNode? node)
    {
        if (ReferenceEquals(SelectedNode, node)) return;
        SelectedNode = node;
        NodeSelected?.Invoke(this, node);
    }

    private void FocusResolvedNode(TopoNode node)
    {
        SetSelectedNodeInternal(node);

        if (_currentPositions.TryGetValue(node.Id, out var pt))
        {
            float vw = (float)Bounds.Width;
            float vh = (float)Bounds.Height;
            if (vw >= 40f && vh >= 40f)
            {
                _zoom = Math.Clamp(MathF.Max(_zoom, 1.15f), MinZoom, MaxZoom);
                _panX = vw * 0.5f - pt.X * _zoom;
                _panY = vh * 0.5f - pt.Y * _zoom;
            }
        }

        InvalidateVisual();
    }

    private void ZoomAtScreenPoint(float factor, SKPoint screenPt)
    {
        float newZoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (MathF.Abs(newZoom - _zoom) < 1e-4f) return;

        float worldX = (screenPt.X - _panX) / _zoom;
        float worldY = (screenPt.Y - _panY) / _zoom;
        _zoom = newZoom;
        _panX = screenPt.X - worldX * _zoom;
        _panY = screenPt.Y - worldY * _zoom;
        InvalidateVisual();
    }

    private SKPoint ScreenToWorld(Point screenPt) =>
        new(((float)screenPt.X - _panX) / _zoom, ((float)screenPt.Y - _panY) / _zoom);

    private TopoNode? HitTestNode(SKPoint worldPt)
    {
        var graph = Graph;
        if (graph is null || _currentPositions.Count == 0) return null;

        float hitRadius = MathF.Max(_nodeRadius + 5f, 13f / _zoom);
        float bestDistSq = hitRadius * hitRadius;
        TopoNode? best = null;

        foreach (var n in graph.Nodes)
        {
            if (n.GroupId is { } gid && _collapsedGroups.Contains(gid))
                continue;
            if (!_currentPositions.TryGetValue(n.Id, out var pt))
                continue;

            float dx = worldPt.X - pt.X;
            float dy = worldPt.Y - pt.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 <= bestDistSq)
            {
                bestDistSq = d2;
                best = n;
            }
        }

        return best;
    }

    private string? HitTestGroupHeader(SKPoint worldPt)
    {
        foreach (var (gid, box) in _currentGroupBoxes)
        {
            if (_collapsedGroups.Contains(gid))
            {
                if (box.Contains(worldPt.X, worldPt.Y))
                    return gid;
            }
            else
            {
                var headerRect = new SKRect(box.Left, box.Top, box.Right, box.Top + TopologyLayoutEngine.GroupHeaderHeight);
                if (headerRect.Contains(worldPt.X, worldPt.Y))
                    return gid;
            }
        }
        return null;
    }

    private static double DistanceSquared(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    private static (float PanX, float PanY, float Zoom) ComputeFitCamera(SKRect bounds, float viewW, float viewH, float padding)
    {
        float availW = MathF.Max(40f, viewW - padding * 2f);
        float availH = MathF.Max(40f, viewH - padding * 2f);
        float bw = MathF.Max(1f, bounds.Width);
        float bh = MathF.Max(1f, bounds.Height);

        float zoom = Math.Clamp(MathF.Min(availW / bw, availH / bh), MinZoom, 2.2f);
        float panX = viewW * 0.5f - bounds.MidX * zoom;
        float panY = viewH * 0.5f - bounds.MidY * zoom;
        return (panX, panY, zoom);
    }

    private static bool MatchesQuery(TopoNode node, string query)
    {
        if (node.Label.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (node.Id.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (node.Port.HasValue && node.Port.Value.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal)) return true;
        if (node.Pid.HasValue && node.Pid.Value.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal)) return true;
        if (!string.IsNullOrEmpty(node.Protocol) && node.Protocol.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(node.GroupLabel) && node.GroupLabel.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(node.ProcessPath) && node.ProcessPath.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // =========================================================================
    // Avalonia Render Entry & Thread-Safe RenderSnapshot Construction
    // =========================================================================

    public override void Render(DrawingContext context)
    {
        float vw = (float)Bounds.Width;
        float vh = (float)Bounds.Height;
        if (vw < 2f || vh < 2f) return;

        var snapshot = BuildRenderSnapshot(vw, vh, _panX, _panY, _zoom, includeHoverTooltip: true);
        context.Custom(new TopologyDrawOperation(new Rect(Bounds.Size), snapshot, _renderer, _drawLock));
    }

    private RenderSnapshot BuildRenderSnapshot(
        float viewW,
        float viewH,
        float panX,
        float panY,
        float zoom,
        bool includeHoverTooltip)
    {
        var graph = Graph;
        bool isDark = IsDarkTheme;
        bool isEn = Localization.Instance.IsEn;
        string emptyHint = Localization.Instance.Get("topo_no_data");

        if (graph is null || graph.Nodes.Count == 0 || _currentPositions.Count == 0)
        {
            return RenderSnapshot.Empty(viewW, viewH, isDark, isEn, emptyHint);
        }

        string? query = SearchQuery?.Trim();
        bool hasSearch = !string.IsNullOrEmpty(query);
        string? focalNodeId = (includeHoverTooltip ? _hoveredNodeId : null) ?? SelectedNode?.Id;
        bool hasFocus = focalNodeId is not null;

        var searchMatches = hasSearch ? new HashSet<string>(StringComparer.Ordinal) : null;
        var groupsWithSearchHit = hasSearch ? new HashSet<string>(StringComparer.Ordinal) : null;

        if (hasSearch && searchMatches is not null && groupsWithSearchHit is not null)
        {
            foreach (var n in graph.Nodes)
            {
                if (MatchesQuery(n, query!))
                {
                    searchMatches.Add(n.Id);
                    if (n.GroupId is { } gid)
                        groupsWithSearchHit.Add(gid);
                }
            }
        }

        // 计算 1-hop 邻域
        HashSet<string>? focusNeighbors = null;
        if (hasFocus && focalNodeId is not null)
        {
            focusNeighbors = new HashSet<string>(StringComparer.Ordinal) { focalNodeId };
            foreach (var e in graph.Edges)
            {
                if (e.From == focalNodeId) focusNeighbors.Add(e.To);
                else if (e.To == focalNodeId) focusNeighbors.Add(e.From);
            }
        }

        bool dimEnabled = hasFocus || (hasSearch && searchMatches is { Count: > 0 });
        bool hasGroups = _currentGroupBoxes.Count > 0;

        // 1. 组框快照
        var groups = new List<RenderGroup>(_currentGroupBoxes.Count);
        foreach (var (gid, box) in _currentGroupBoxes)
        {
            bool collapsed = _collapsedGroups.Contains(gid);
            _groupLabels.TryGetValue(gid, out var label);
            _groupChildCounts.TryGetValue(gid, out int childCount);
            bool isHovered = includeHoverTooltip && _hoveredGroupId == gid;
            bool hasSearchInGroup = groupsWithSearchHit is not null && groupsWithSearchHit.Contains(gid);

            groups.Add(new RenderGroup(
                gid,
                label ?? gid,
                childCount,
                box,
                collapsed,
                isHovered,
                hasSearchInGroup));
        }

        // 2. 可见节点快照（折叠组的子节点不单独绘制）
        var renderNodes = new List<RenderNode>(graph.Nodes.Count);
        var nodeRadiusMap = new Dictionary<string, float>(graph.Nodes.Count, StringComparer.Ordinal);

        foreach (var n in graph.Nodes)
        {
            bool inCollapsed = n.GroupId is { } gid && _collapsedGroups.Contains(gid);
            if (inCollapsed) continue;
            if (!_currentPositions.TryGetValue(n.Id, out var pos)) continue;

            float r = hasGroups && n.GroupId is not null
                ? _nodeRadius
                : _nodeRadius + Math.Clamp(MathF.Log2(1f + n.Weight) * 1.15f, 0f, 5f);
            nodeRadiusMap[n.Id] = r;

            bool isSelected = SelectedNode is not null && SelectedNode.Id == n.Id;
            bool isHovered = includeHoverTooltip && _hoveredNodeId == n.Id;
            bool isSearchHit = searchMatches is not null && searchMatches.Contains(n.Id);
            bool isNeighbor = focusNeighbors is not null && focusNeighbors.Contains(n.Id);

            bool isHighlighted = isSelected || isHovered || isNeighbor || (!hasFocus && isSearchHit);
            bool isDimmed = dimEnabled && !isHighlighted;

            renderNodes.Add(new RenderNode(
                n.Id,
                n.Label,
                n.Kind,
                n.Weight,
                pos,
                r,
                isSelected,
                isHovered,
                isSearchHit,
                isDimmed));
        }

        // 3. 边快照（折叠组聚合 + 双向检测 + 精确端点裁剪信息）
        var aggregatedEdges = new Dictionary<(string FromKey, string ToKey), EdgeAccum>(graph.Edges.Count);
        var endpointPos = new Dictionary<string, SKPoint>();
        var endpointStopBox = new Dictionary<string, SKRect?>();

        foreach (var e in graph.Edges)
        {
            if (!_nodeById.TryGetValue(e.From, out var fromNode) ||
                !_nodeById.TryGetValue(e.To, out var toNode))
                continue;

            bool fromCollapsed = fromNode.GroupId is { } fg && _collapsedGroups.Contains(fg);
            bool toCollapsed = toNode.GroupId is { } tg && _collapsedGroups.Contains(tg);

            string fromKey = fromCollapsed ? $"__grp__:{fromNode.GroupId}" : e.From;
            string toKey = toCollapsed ? $"__grp__:{toNode.GroupId}" : e.To;
            if (fromKey == toKey) continue;

            SKPoint p1;
            if (fromCollapsed && _currentGroupBoxes.TryGetValue(fromNode.GroupId!, out var fb))
            {
                p1 = new SKPoint(fb.MidX, fb.MidY);
                endpointStopBox[fromKey] = fb;
            }
            else if (_currentPositions.TryGetValue(e.From, out var np1))
            {
                p1 = np1;
                endpointStopBox[fromKey] = null;
            }
            else continue;

            SKPoint p2;
            if (toCollapsed && _currentGroupBoxes.TryGetValue(toNode.GroupId!, out var tb))
            {
                p2 = new SKPoint(tb.MidX, tb.MidY);
                endpointStopBox[toKey] = tb;
            }
            else if (_currentPositions.TryGetValue(e.To, out var np2))
            {
                p2 = np2;
                endpointStopBox[toKey] = null;
            }
            else continue;

            endpointPos[fromKey] = p1;
            endpointPos[toKey] = p2;

            bool isExternal = toNode.Kind == "ext" || fromNode.Kind == "ext" || e.To.StartsWith("ext:", StringComparison.Ordinal);
            bool isHighlighted = hasFocus
                ? (e.From == focalNodeId || e.To == focalNodeId)
                : (searchMatches is not null && (searchMatches.Contains(e.From) || searchMatches.Contains(e.To)));

            var key = (fromKey, toKey);
            if (aggregatedEdges.TryGetValue(key, out var acc))
            {
                acc.Count += e.Count;
                acc.IsExternal |= isExternal;
                acc.IsHighlighted |= isHighlighted;
                aggregatedEdges[key] = acc;
            }
            else
            {
                aggregatedEdges[key] = new EdgeAccum(e.Count, isExternal, isHighlighted, toCollapsed ? 0f : nodeRadiusMap.GetValueOrDefault(e.To, _nodeRadius));
            }
        }

        var renderEdges = new List<RenderEdge>(aggregatedEdges.Count);
        foreach (var ((fromKey, toKey), acc) in aggregatedEdges)
        {
            var p1 = endpointPos[fromKey];
            var p2 = endpointPos[toKey];
            bool isBidirectional = aggregatedEdges.ContainsKey((toKey, fromKey));
            bool isDimmed = dimEnabled && !acc.IsHighlighted;
            endpointStopBox.TryGetValue(toKey, out var targetBox);

            renderEdges.Add(new RenderEdge(
                p1,
                p2,
                acc.Count,
                acc.IsExternal,
                isBidirectional,
                acc.IsHighlighted,
                isDimmed,
                acc.TargetNodeRadius,
                targetBox));
        }

        // 4. Tooltip 快照
        TooltipData? tooltip = null;
        if (includeHoverTooltip)
        {
            if (_hoveredNodeId is not null && _nodeById.TryGetValue(_hoveredNodeId, out var hn))
            {
                tooltip = BuildNodeTooltip(hn, _hoverScreenPos, isEn);
            }
            else if (_hoveredGroupId is not null && _groupLabels.TryGetValue(_hoveredGroupId, out var gl))
            {
                _groupChildCounts.TryGetValue(_hoveredGroupId, out int cnt);
                bool collapsed = _collapsedGroups.Contains(_hoveredGroupId);
                tooltip = BuildGroupTooltip(gl, cnt, collapsed, _hoverScreenPos, isEn);
            }
        }

        return new RenderSnapshot(
            viewW,
            viewH,
            panX,
            panY,
            zoom,
            _nodeRadius,
            isDark,
            isEn,
            emptyHint,
            graph.Nodes.Count,
            graph.Edges.Count,
            groups,
            renderNodes,
            renderEdges,
            tooltip);
    }

    private static TooltipData BuildNodeTooltip(TopoNode node, SKPoint screenPos, bool isEn)
    {
        string kindBadge = node.Kind switch
        {
            "port" => "PORT",
            "ext" => "EXT",
            _ => "PROC",
        };

        var lines = new List<string>(5);
        if (node.Port.HasValue)
        {
            string proto = string.IsNullOrEmpty(node.Protocol) ? "TCP/UDP" : node.Protocol.ToUpperInvariant();
            lines.Add(isEn ? $"Endpoint: {proto} :{node.Port.Value}" : $"端点: {proto} :{node.Port.Value}");
        }
        if (!string.IsNullOrWhiteSpace(node.GroupLabel))
        {
            string pidPart = node.Pid.HasValue ? $" (PID {node.Pid.Value})" : string.Empty;
            lines.Add(isEn ? $"Process: {node.GroupLabel}{pidPart}" : $"所属进程: {node.GroupLabel}{pidPart}");
        }
        else if (node.Pid.HasValue)
        {
            lines.Add($"PID: {node.Pid.Value}");
        }

        if (!string.IsNullOrWhiteSpace(node.ProcessPath))
        {
            string path = node.ProcessPath.Length > 52
                ? "…" + node.ProcessPath.Substring(node.ProcessPath.Length - 51)
                : node.ProcessPath;
            lines.Add(isEn ? $"Path: {path}" : $"路径: {path}");
        }

        if (node.ChildCount > 0)
        {
            lines.Add(isEn
                ? $"Connections: {node.Weight} · Ports: {node.ChildCount}"
                : $"连接权重: {node.Weight} · 监听端口: {node.ChildCount}");
        }
        else
        {
            lines.Add(isEn ? $"Connections: {node.Weight}" : $"连接权重: {node.Weight}");
        }

        string footer = isEn
            ? "Click for details · Double-click to inspect"
            : "单击查看详情 · 双击打开端口侦探";

        return new TooltipData(node.Label, kindBadge, node.Kind, lines, footer, screenPos);
    }

    private static TooltipData BuildGroupTooltip(string groupLabel, int childCount, bool collapsed, SKPoint screenPos, bool isEn)
    {
        var lines = new List<string>(2)
        {
            isEn ? $"Listening ports: {childCount}" : $"包含端口数: {childCount}",
        };
        string footer = collapsed
            ? (isEn ? "Click to expand group" : "单击展开进程分组")
            : (isEn ? "Click header to collapse group" : "单击标题栏折叠分组");

        return new TooltipData(groupLabel, "GROUP", "proc", lines, footer, screenPos);
    }

    // =========================================================================
    // Immutable Render Snapshot Types & Custom Draw Operation
    // =========================================================================

    private struct EdgeAccum(int count, bool isExternal, bool isHighlighted, float targetNodeRadius)
    {
        public int Count = count;
        public bool IsExternal = isExternal;
        public bool IsHighlighted = isHighlighted;
        public float TargetNodeRadius = targetNodeRadius;
    }

    private readonly record struct RenderGroup(
        string GroupId,
        string Label,
        int ChildCount,
        SKRect Box,
        bool IsCollapsed,
        bool IsHovered,
        bool HasSearchMatch);

    private readonly record struct RenderNode(
        string Id,
        string Label,
        string Kind,
        int Weight,
        SKPoint Position,
        float Radius,
        bool IsSelected,
        bool IsHovered,
        bool IsSearchMatch,
        bool IsDimmed);

    private readonly record struct RenderEdge(
        SKPoint From,
        SKPoint To,
        int Count,
        bool IsExternal,
        bool IsBidirectional,
        bool IsHighlighted,
        bool IsDimmed,
        float TargetNodeRadius,
        SKRect? TargetBox);

    private sealed record TooltipData(
        string Title,
        string KindBadge,
        string Kind,
        List<string> Lines,
        string Footer,
        SKPoint ScreenPos);

    private sealed class RenderSnapshot
    {
        public float ViewW { get; }
        public float ViewH { get; }
        public float PanX { get; }
        public float PanY { get; }
        public float Zoom { get; }
        public float NodeRadius { get; }
        public bool IsDarkTheme { get; }
        public bool IsEn { get; }
        public string EmptyHint { get; }
        public int TotalNodeCount { get; }
        public int TotalEdgeCount { get; }
        public List<RenderGroup> Groups { get; }
        public List<RenderNode> Nodes { get; }
        public List<RenderEdge> Edges { get; }
        public TooltipData? Tooltip { get; }

        public RenderSnapshot(
            float viewW,
            float viewH,
            float panX,
            float panY,
            float zoom,
            float nodeRadius,
            bool isDarkTheme,
            bool isEn,
            string emptyHint,
            int totalNodeCount,
            int totalEdgeCount,
            List<RenderGroup> groups,
            List<RenderNode> nodes,
            List<RenderEdge> edges,
            TooltipData? tooltip)
        {
            ViewW = viewW;
            ViewH = viewH;
            PanX = panX;
            PanY = panY;
            Zoom = zoom;
            NodeRadius = nodeRadius;
            IsDarkTheme = isDarkTheme;
            IsEn = isEn;
            EmptyHint = emptyHint;
            TotalNodeCount = totalNodeCount;
            TotalEdgeCount = totalEdgeCount;
            Groups = groups;
            Nodes = nodes;
            Edges = edges;
            Tooltip = tooltip;
        }

        public static RenderSnapshot Empty(float viewW, float viewH, bool isDark, bool isEn, string emptyHint) =>
            new(viewW, viewH, 0f, 0f, 1f, 16f, isDark, isEn, emptyHint, 0, 0,
                new List<RenderGroup>(), new List<RenderNode>(), new List<RenderEdge>(), null);
    }

    private sealed class TopologyDrawOperation : ICustomDrawOperation
    {
        private readonly RenderSnapshot _snapshot;
        private readonly SkiaTopologyRenderer _renderer;
        private readonly object _drawLock;

        public TopologyDrawOperation(
            Rect bounds,
            RenderSnapshot snapshot,
            SkiaTopologyRenderer renderer,
            object drawLock)
        {
            Bounds = bounds;
            _snapshot = snapshot;
            _renderer = renderer;
            _drawLock = drawLock;
        }

        public Rect Bounds { get; }

        public void Dispose() { }

        public bool Equals(ICustomDrawOperation? other) => false;

        public bool HitTest(Point p) => Bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature leaseFeature)
                return;

            using var lease = leaseFeature.Lease();
            lock (_drawLock)
            {
                _renderer.DrawScene(lease.SkCanvas, _snapshot);
            }
        }
    }

    // =========================================================================
    // Cached SkiaSharp Renderer (MD3 Cool Tonal + Windows Metro Flat + CJK Safe)
    // =========================================================================

    private sealed class SkiaTopologyRenderer
    {
        private static readonly float[] QuantizedWidths = [1.0f, 2.0f, 3.0f, 4.5f];

        private bool _initialized;
        private SKTypeface? _regularTypeface;
        private SKTypeface? _boldTypeface;

        // 预缓存字体
        private SKFont? _nodeFont;
        private SKFont? _groupHeaderFont;
        private SKFont? _badgeFont;
        private SKFont? _edgeCountFont;
        private SKFont? _hudFont;
        private SKFont? _tooltipTitleFont;
        private SKFont? _tooltipBodyFont;
        private SKFont? _tooltipHintFont;
        private SKFont? _emptyFont;

        // 预缓存通用画笔
        private SKPaint? _fillPaint;
        private SKPaint? _strokePaint;
        private SKPaint? _textPaint;
        private SKPaint? _dotPaint;

        // 合批路径池（避免每帧分配）
        // 4 种量化线宽 × 2 种颜色（内部/外部） × 2 种透明状态（常规/弱化） = 16 条复用路径
        private SKPath[]? _edgeBatchPaths;
        private SKPath[]? _arrowBatchPaths; // 4 条：内部常规 / 外部常规 / 内部弱化 / 外部弱化
        private SKPath? _highlightInternalPath;
        private SKPath? _highlightExternalPath;
        private SKPath? _highlightInternalArrows;
        private SKPath? _highlightExternalArrows;

        private readonly List<SKPoint> _dotBuffer = new(1024);
        private readonly HashSet<long> _labelOccupancy = new(256);
        private readonly List<RenderNode> _labelPriorityNodes = new(256);
        private readonly List<(SKPoint Pos, int Count, bool Highlighted)> _edgeLabels = new(128);

        private void EnsureInitialized()
        {
            if (_initialized) return;

            _regularTypeface = ResolveCjkUiTypeface(bold: false);
            _boldTypeface = ResolveCjkUiTypeface(bold: true);

            _nodeFont = CreateFont(_regularTypeface, 11.5f);
            _groupHeaderFont = CreateFont(_boldTypeface, 12f);
            _badgeFont = CreateFont(_boldTypeface, 10f);
            _edgeCountFont = CreateFont(_regularTypeface, 10f);
            _hudFont = CreateFont(_regularTypeface, 11.5f);
            _tooltipTitleFont = CreateFont(_boldTypeface, 12.5f);
            _tooltipBodyFont = CreateFont(_regularTypeface, 11.5f);
            _tooltipHintFont = CreateFont(_regularTypeface, 10.5f);
            _emptyFont = CreateFont(_regularTypeface, 14f);

            _fillPaint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
            _strokePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                IsAntialias = true,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
            };
            _textPaint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
            _dotPaint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = false, StrokeCap = SKStrokeCap.Round };

            _edgeBatchPaths = new SKPath[16];
            for (int i = 0; i < _edgeBatchPaths.Length; i++) _edgeBatchPaths[i] = new SKPath();

            _arrowBatchPaths = new SKPath[4];
            for (int i = 0; i < _arrowBatchPaths.Length; i++) _arrowBatchPaths[i] = new SKPath();

            _highlightInternalPath = new SKPath();
            _highlightExternalPath = new SKPath();
            _highlightInternalArrows = new SKPath();
            _highlightExternalArrows = new SKPath();

            _initialized = true;
        }

        public void DisposeResources()
        {
            if (!_initialized) return;

            _nodeFont?.Dispose();
            _groupHeaderFont?.Dispose();
            _badgeFont?.Dispose();
            _edgeCountFont?.Dispose();
            _hudFont?.Dispose();
            _tooltipTitleFont?.Dispose();
            _tooltipBodyFont?.Dispose();
            _tooltipHintFont?.Dispose();
            _emptyFont?.Dispose();

            _fillPaint?.Dispose();
            _strokePaint?.Dispose();
            _textPaint?.Dispose();
            _dotPaint?.Dispose();

            if (_edgeBatchPaths is not null)
                foreach (var p in _edgeBatchPaths) p.Dispose();
            if (_arrowBatchPaths is not null)
                foreach (var p in _arrowBatchPaths) p.Dispose();

            _highlightInternalPath?.Dispose();
            _highlightExternalPath?.Dispose();
            _highlightInternalArrows?.Dispose();
            _highlightExternalArrows?.Dispose();

            if (!ReferenceEquals(_regularTypeface, SKTypeface.Default))
                _regularTypeface?.Dispose();
            if (!ReferenceEquals(_boldTypeface, SKTypeface.Default) && !ReferenceEquals(_boldTypeface, _regularTypeface))
                _boldTypeface?.Dispose();

            _initialized = false;
        }

        private static SKFont CreateFont(SKTypeface tf, float size) =>
            new(tf, size)
            {
                Edging = SKFontEdging.SubpixelAntialias,
                Subpixel = true,
            };

        private static SKTypeface ResolveCjkUiTypeface(bool bold)
        {
            var style = bold ? SKFontStyle.Bold : SKFontStyle.Normal;
            string[] candidates = ["Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "PingFang SC", "Noto Sans CJK SC"];
            foreach (var family in candidates)
            {
                var tf = SKTypeface.FromFamilyName(family, style);
                if (tf is not null && tf.GetGlyph('端') != 0 && tf.GetGlyph('A') != 0)
                    return tf;
                tf?.Dispose();
            }

            var matched = SKFontManager.Default.MatchCharacter('端');
            return matched ?? SKTypeface.Default;
        }

        public void DrawScene(SKCanvas canvas, RenderSnapshot snap)
        {
            EnsureInitialized();
            var palette = snap.IsDarkTheme ? ThemePalette.Dark : ThemePalette.Light;

            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, snap.ViewW, snap.ViewH));

            // Layer 0: 背景（使用 DrawRect 严守 ClipRect，避免影响宿主窗口其他区域）
            _fillPaint!.Color = palette.CanvasBg;
            canvas.DrawRect(new SKRect(0, 0, snap.ViewW, snap.ViewH), _fillPaint);

            if (snap.TotalNodeCount == 0)
            {
                DrawEmptyState(canvas, snap, palette);
                canvas.Restore();
                return;
            }

            // 计算可见世界矩形（用于视口裁剪）
            float marginW = 90f / MathF.Max(snap.Zoom, 0.1f);
            var visibleWorld = new SKRect(
                -snap.PanX / snap.Zoom - marginW,
                -snap.PanY / snap.Zoom - marginW,
                (snap.ViewW - snap.PanX) / snap.Zoom + marginW,
                (snap.ViewH - snap.PanY) / snap.Zoom + marginW);

            // 进入世界坐标系
            canvas.Save();
            canvas.Translate(snap.PanX, snap.PanY);
            canvas.Scale(snap.Zoom, snap.Zoom);

            // Layer 0.5: 细微点阵网格（仅放大到合适比例时绘制）
            if (snap.Zoom >= 0.45f)
                DrawDotGrid(canvas, visibleWorld, snap.Zoom, palette);

            // Layer 1: 分组容器（扁平 Metro 容器，无厚重阴影）
            DrawGroupBoxesWorld(canvas, snap.Groups, visibleWorld, snap.Zoom, palette);

            // Layer 2: 边与箭头（SKPath 量化线宽合批 + 双向曲线分离）
            DrawEdgesWorld(canvas, snap.Edges, visibleWorld, snap.Zoom, palette);

            // Layer 3: 节点圆与选中/搜索高亮环
            int visibleNodeCount = DrawNodesWorld(canvas, snap.Nodes, visibleWorld, snap.Zoom, palette);

            // 退出世界坐标系，进入屏幕坐标系绘制清晰无模糊文字与 HUD
            canvas.Restore();

            // Layer 3.5: 清晰屏幕空间文本（组标题、边权重标签、防重叠节点标签）
            DrawGroupHeadersScreen(canvas, snap, visibleWorld, palette);
            DrawEdgeCountLabelsScreen(canvas, snap, palette);
            DrawNodeLabelsScreen(canvas, snap, visibleWorld, visibleNodeCount, palette);

            // Layer 4: 左下角极简 Metro HUD 图例与状态
            DrawBottomLeftHud(canvas, snap, palette);

            // Layer 5: 悬停 Tooltip 卡片
            if (snap.Tooltip is not null)
                DrawTooltip(canvas, snap.Tooltip, snap.ViewW, snap.ViewH, palette);

            canvas.Restore();
        }

        private void DrawEmptyState(SKCanvas canvas, RenderSnapshot snap, ThemePalette palette)
        {
            _textPaint!.Color = palette.MutedText;
            float w = MeasureTextWidth(_emptyFont!, snap.EmptyHint);
            var m = _emptyFont!.Metrics;
            float x = (snap.ViewW - w) * 0.5f;
            float y = (snap.ViewH - (m.Ascent + m.Descent)) * 0.5f;
            canvas.DrawText(snap.EmptyHint, x, y, _emptyFont, _textPaint);
        }

        private void DrawDotGrid(SKCanvas canvas, SKRect visibleWorld, float zoom, ThemePalette palette)
        {
            float step = zoom >= 0.9f ? 32f : 64f;
            float approxCols = visibleWorld.Width / step;
            float approxRows = visibleWorld.Height / step;
            while (approxCols * approxRows > 2200f)
            {
                step *= 2f;
                approxCols = visibleWorld.Width / step;
                approxRows = visibleWorld.Height / step;
            }

            float startX = MathF.Floor(visibleWorld.Left / step) * step;
            float startY = MathF.Floor(visibleWorld.Top / step) * step;

            _dotBuffer.Clear();
            for (float x = startX; x <= visibleWorld.Right; x += step)
            {
                for (float y = startY; y <= visibleWorld.Bottom; y += step)
                    _dotBuffer.Add(new SKPoint(x, y));
            }

            if (_dotBuffer.Count == 0) return;

            _dotPaint!.Color = palette.DotGrid;
            _dotPaint.StrokeWidth = Math.Clamp(1.6f / zoom, 1.0f, 3.0f);
            canvas.DrawPoints(SKPointMode.Points, _dotBuffer.ToArray(), _dotPaint);
        }

        private void DrawGroupBoxesWorld(
            SKCanvas canvas,
            List<RenderGroup> groups,
            SKRect visibleWorld,
            float zoom,
            ThemePalette palette)
        {
            if (groups.Count == 0) return;

            float borderStroke = Math.Clamp(1.1f / zoom, 0.75f, 2.0f);
            float cornerRadius = 6f;

            foreach (var g in groups)
            {
                if (!RectIntersects(g.Box, visibleWorld)) continue;

                _fillPaint!.Color = g.IsCollapsed ? palette.CollapsedGroupBg : palette.GroupBg;
                canvas.DrawRoundRect(g.Box, cornerRadius, cornerRadius, _fillPaint);

                _strokePaint!.StrokeWidth = (g.IsHovered || g.HasSearchMatch) ? borderStroke * 1.6f : borderStroke;
                _strokePaint.Color = g.HasSearchMatch
                    ? palette.SearchAccent
                    : (g.IsHovered ? palette.FocusAccent : palette.GroupBorder);
                canvas.DrawRoundRect(g.Box, cornerRadius, cornerRadius, _strokePaint);

                if (!g.IsCollapsed)
                {
                    float headerBottom = g.Box.Top + TopologyLayoutEngine.GroupHeaderHeight;
                    _strokePaint.StrokeWidth = Math.Clamp(0.9f / zoom, 0.6f, 1.5f);
                    _strokePaint.Color = palette.GroupDivider;
                    canvas.DrawLine(g.Box.Left + 1f, headerBottom, g.Box.Right - 1f, headerBottom, _strokePaint);
                }
            }
        }

        private void DrawEdgesWorld(
            SKCanvas canvas,
            List<RenderEdge> edges,
            SKRect visibleWorld,
            float zoom,
            ThemePalette palette)
        {
            if (edges.Count == 0) return;

            foreach (var p in _edgeBatchPaths!) p.Reset();
            foreach (var p in _arrowBatchPaths!) p.Reset();
            _highlightInternalPath!.Reset();
            _highlightExternalPath!.Reset();
            _highlightInternalArrows!.Reset();
            _highlightExternalArrows!.Reset();
            _edgeLabels.Clear();

            bool collectAllEdgeLabels = zoom >= 0.75f;

            foreach (var e in edges)
            {
                // 视口裁剪（给曲线控制点预留 40px 边距）
                float minX = MathF.Min(e.From.X, e.To.X) - 40f;
                float maxX = MathF.Max(e.From.X, e.To.X) + 40f;
                float minY = MathF.Min(e.From.Y, e.To.Y) - 40f;
                float maxY = MathF.Max(e.From.Y, e.To.Y) + 40f;
                if (maxX < visibleWorld.Left || minX > visibleWorld.Right ||
                    maxY < visibleWorld.Top || minY > visibleWorld.Bottom)
                    continue;

                float dx = e.To.X - e.From.X;
                float dy = e.To.Y - e.From.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist < 4f) continue;

                float ux = dx / dist;
                float uy = dy / dist;

                SKPoint ctrl;
                float tangX, tangY;
                SKPoint labelMid;

                if (e.IsBidirectional)
                {
                    float offset = Math.Clamp(dist * 0.14f, 14f, 34f);
                    float perpX = -uy;
                    float perpY = ux;
                    ctrl = new SKPoint(
                        (e.From.X + e.To.X) * 0.5f + perpX * offset,
                        (e.From.Y + e.To.Y) * 0.5f + perpY * offset);

                    // 二次贝塞尔在终点处的切线方向 = Normalize(To - Ctrl)
                    float tdx = e.To.X - ctrl.X;
                    float tdy = e.To.Y - ctrl.Y;
                    float tlen = MathF.Sqrt(tdx * tdx + tdy * tdy);
                    if (tlen > 1e-3f)
                    {
                        tangX = tdx / tlen;
                        tangY = tdy / tlen;
                    }
                    else
                    {
                        tangX = ux;
                        tangY = uy;
                    }

                    // 贝塞尔中点 t = 0.5
                    labelMid = new SKPoint(
                        0.25f * e.From.X + 0.5f * ctrl.X + 0.25f * e.To.X,
                        0.25f * e.From.Y + 0.5f * ctrl.Y + 0.25f * e.To.Y);
                }
                else
                {
                    ctrl = default;
                    tangX = ux;
                    tangY = uy;
                    labelMid = new SKPoint((e.From.X + e.To.X) * 0.5f, (e.From.Y + e.To.Y) * 0.5f);
                }

                // 计算箭头顶点距离目标中心的退让距离（节点圆或折叠组矩形边框）
                float stopDist;
                if (e.TargetBox is { } tb)
                {
                    float halfW = tb.Width * 0.5f;
                    float halfH = tb.Height * 0.5f;
                    float tx = MathF.Abs(tangX) > 1e-4f ? halfW / MathF.Abs(tangX) : float.MaxValue;
                    float ty = MathF.Abs(tangY) > 1e-4f ? halfH / MathF.Abs(tangY) : float.MaxValue;
                    stopDist = MathF.Min(tx, ty) + 4f;
                }
                else
                {
                    stopDist = e.TargetNodeRadius + 4.5f;
                }

                if (dist <= stopDist + 4f) continue;

                var tip = new SKPoint(e.To.X - tangX * stopDist, e.To.Y - tangY * stopDist);
                float arrowLen = e.IsHighlighted ? 9.5f : 8.2f;
                float arrowHalfW = e.IsHighlighted ? 4.4f : 3.7f;
                var lineEnd = new SKPoint(tip.X - tangX * (arrowLen * 0.65f), tip.Y - tangY * (arrowLen * 0.65f));

                SKPath linePath;
                SKPath arrowPath;

                if (e.IsHighlighted)
                {
                    linePath = e.IsExternal ? _highlightExternalPath : _highlightInternalPath;
                    arrowPath = e.IsExternal ? _highlightExternalArrows : _highlightInternalArrows;
                }
                else
                {
                    int wBucket = QuantizeWidthBucket(e.Count);
                    int colorBit = e.IsExternal ? 1 : 0;
                    int dimBit = e.IsDimmed ? 1 : 0;
                    int pathIdx = (dimBit << 3) | (colorBit << 2) | wBucket;
                    linePath = _edgeBatchPaths[pathIdx];
                    arrowPath = _arrowBatchPaths[(dimBit << 1) | colorBit];
                }

                linePath.MoveTo(e.From);
                if (e.IsBidirectional)
                    linePath.QuadTo(ctrl, lineEnd);
                else
                    linePath.LineTo(lineEnd);

                // 实心三角形箭头
                float px = -tangY;
                float py = tangX;
                float bx = tip.X - tangX * arrowLen;
                float by = tip.Y - tangY * arrowLen;
                arrowPath.MoveTo(tip);
                arrowPath.LineTo(bx + px * arrowHalfW, by + py * arrowHalfW);
                arrowPath.LineTo(bx - px * arrowHalfW, by - py * arrowHalfW);
                arrowPath.Close();

                if ((e.IsHighlighted || (collectAllEdgeLabels && !e.IsDimmed)) && _edgeLabels.Count < 160)
                {
                    _edgeLabels.Add((labelMid, e.Count, e.IsHighlighted));
                }
            }

            // 批量绘制弱化边 + 常规边
            for (int dimBit = 1; dimBit >= 0; dimBit--)
            {
                byte alpha = dimBit == 1 ? (byte)54 : (byte)175;
                for (int colorBit = 0; colorBit <= 1; colorBit++)
                {
                    var baseColor = colorBit == 1 ? palette.ExternalEdge : palette.InternalEdge;
                    var strokeColor = baseColor.WithAlpha(alpha);
                    _strokePaint!.Color = strokeColor;

                    for (int wb = 0; wb < 4; wb++)
                    {
                        var path = _edgeBatchPaths[(dimBit << 3) | (colorBit << 2) | wb];
                        if (path.IsEmpty) continue;
                        _strokePaint.StrokeWidth = QuantizedWidths[wb];
                        canvas.DrawPath(path, _strokePaint);
                    }

                    var arrows = _arrowBatchPaths[(dimBit << 1) | colorBit];
                    if (!arrows.IsEmpty)
                    {
                        _fillPaint!.Color = strokeColor;
                        canvas.DrawPath(arrows, _fillPaint);
                    }
                }
            }

            // 顶层绘制高亮边
            if (!_highlightInternalPath.IsEmpty)
            {
                _strokePaint!.Color = palette.InternalEdge;
                _strokePaint.StrokeWidth = 2.6f;
                canvas.DrawPath(_highlightInternalPath, _strokePaint);
                _fillPaint!.Color = palette.InternalEdge;
                canvas.DrawPath(_highlightInternalArrows, _fillPaint);
            }

            if (!_highlightExternalPath.IsEmpty)
            {
                _strokePaint!.Color = palette.ExternalEdge;
                _strokePaint.StrokeWidth = 2.6f;
                canvas.DrawPath(_highlightExternalPath, _strokePaint);
                _fillPaint!.Color = palette.ExternalEdge;
                canvas.DrawPath(_highlightExternalArrows, _fillPaint);
            }
        }

        private int DrawNodesWorld(
            SKCanvas canvas,
            List<RenderNode> nodes,
            SKRect visibleWorld,
            float zoom,
            ThemePalette palette)
        {
            int visibleCount = 0;
            float baseStroke = Math.Clamp(1.6f / MathF.Sqrt(MathF.Max(zoom, 0.25f)), 1.1f, 2.4f);

            foreach (var n in nodes)
            {
                float r = n.Radius;
                if (n.Position.X + r + 10f < visibleWorld.Left || n.Position.X - r - 10f > visibleWorld.Right ||
                    n.Position.Y + r + 10f < visibleWorld.Top || n.Position.Y - r - 10f > visibleWorld.Bottom)
                    continue;

                visibleCount++;

                var (fillCol, strokeCol) = n.Kind switch
                {
                    "port" => (palette.PortFill, palette.PortStroke),
                    "ext" => (palette.ExtFill, palette.ExtStroke),
                    _ => (palette.ProcFill, palette.ProcStroke),
                };

                byte alpha = n.IsDimmed ? (byte)56 : (byte)255;

                // 选中 / 悬停外圈轻柔光晕（扁平环，非重阴影）
                if (n.IsSelected || n.IsHovered)
                {
                    _fillPaint!.Color = palette.FocusAccent.WithAlpha(42);
                    canvas.DrawCircle(n.Position, r + 6.5f, _fillPaint);
                }

                // 主圆填充 + 边框
                _fillPaint!.Color = fillCol.WithAlpha(alpha);
                canvas.DrawCircle(n.Position, r, _fillPaint);

                _strokePaint!.Color = strokeCol.WithAlpha(alpha);
                _strokePaint.StrokeWidth = (n.IsSelected || n.IsHovered) ? baseStroke * 1.45f : baseStroke;
                canvas.DrawCircle(n.Position, r, _strokePaint);

                // 搜索命中琥珀外环
                if (n.IsSearchMatch)
                {
                    _strokePaint.Color = palette.SearchAccent;
                    _strokePaint.StrokeWidth = baseStroke * 1.4f;
                    canvas.DrawCircle(n.Position, r + 4.2f, _strokePaint);
                }
                else if (n.IsSelected || n.IsHovered)
                {
                    _strokePaint.Color = palette.FocusAccent;
                    _strokePaint.StrokeWidth = baseStroke * 1.25f;
                    canvas.DrawCircle(n.Position, r + 3.2f, _strokePaint);
                }
            }

            return visibleCount;
        }

        private void DrawGroupHeadersScreen(
            SKCanvas canvas,
            RenderSnapshot snap,
            SKRect visibleWorld,
            ThemePalette palette)
        {
            if (snap.Groups.Count == 0) return;

            var headerMetrics = _groupHeaderFont!.Metrics;
            var badgeMetrics = _badgeFont!.Metrics;

            foreach (var g in snap.Groups)
            {
                if (!RectIntersects(g.Box, visibleWorld)) continue;

                float sx = g.Box.Left * snap.Zoom + snap.PanX;
                float sy = g.Box.Top * snap.Zoom + snap.PanY;
                float sw = g.Box.Width * snap.Zoom;
                float sh = (g.IsCollapsed ? g.Box.Height : TopologyLayoutEngine.GroupHeaderHeight) * snap.Zoom;

                if (sw < 36f || sh < 12f) continue;

                float centerY = sy + sh * 0.5f;

                // 左侧折叠/展开符号（+ / −）
                float iconSize = Math.Clamp(sh * 0.34f, 6f, 9f);
                float iconCx = sx + 12f;
                _strokePaint!.Color = g.IsHovered ? palette.FocusAccent : palette.MutedText;
                _strokePaint.StrokeWidth = 1.4f;
                canvas.DrawLine(iconCx - iconSize * 0.5f, centerY, iconCx + iconSize * 0.5f, centerY, _strokePaint);
                if (g.IsCollapsed)
                    canvas.DrawLine(iconCx, centerY - iconSize * 0.5f, iconCx, centerY + iconSize * 0.5f, _strokePaint);

                // 右侧端口数量角标
                string badgeText = g.IsCollapsed
                    ? (snap.IsEn ? $"{g.ChildCount} ports" : $"{g.ChildCount} 端口")
                    : g.ChildCount.ToString(CultureInfo.InvariantCulture);
                float badgeTextW = MeasureTextWidth(_badgeFont, badgeText);
                float badgePadX = 6f;
                float badgeW = badgeTextW + badgePadX * 2f;
                float badgeH = 16f;
                float badgeRight = sx + sw - 7f;
                float badgeLeft = badgeRight - badgeW;

                bool drawBadge = sw >= badgeW + 46f;
                if (drawBadge)
                {
                    var badgeRect = new SKRect(badgeLeft, centerY - badgeH * 0.5f, badgeRight, centerY + badgeH * 0.5f);
                    _fillPaint!.Color = palette.GroupBadgeBg;
                    canvas.DrawRoundRect(badgeRect, 4f, 4f, _fillPaint);

                    _textPaint!.Color = palette.MutedText;
                    float by = centerY - (badgeMetrics.Ascent + badgeMetrics.Descent) * 0.5f;
                    canvas.DrawText(badgeText, badgeLeft + badgePadX, by, _badgeFont, _textPaint);
                }

                // 组标题文本（自动按可用宽度截断加省略号）
                float titleLeft = iconCx + iconSize * 0.5f + 7f;
                float titleMaxW = (drawBadge ? badgeLeft - 6f : sx + sw - 8f) - titleLeft;
                if (titleMaxW >= 18f)
                {
                    string display = EllipsizeText(g.Label, _groupHeaderFont, titleMaxW);
                    _textPaint!.Color = palette.GroupHeaderText;
                    float ty = centerY - (headerMetrics.Ascent + headerMetrics.Descent) * 0.5f;
                    canvas.DrawText(display, titleLeft, ty, _groupHeaderFont, _textPaint);
                }
            }
        }

        private void DrawEdgeCountLabelsScreen(SKCanvas canvas, RenderSnapshot snap, ThemePalette palette)
        {
            if (_edgeLabels.Count == 0) return;

            var m = _edgeCountFont!.Metrics;
            foreach (var (worldPos, count, highlighted) in _edgeLabels)
            {
                float sx = worldPos.X * snap.Zoom + snap.PanX;
                float sy = worldPos.Y * snap.Zoom + snap.PanY;
                if (sx < -20f || sx > snap.ViewW + 20f || sy < -20f || sy > snap.ViewH + 20f)
                    continue;

                string text = count.ToString(CultureInfo.InvariantCulture);
                float tw = MeasureTextWidth(_edgeCountFont, text);
                float pw = tw + 8f;
                float ph = 14f;
                var pill = new SKRect(sx - pw * 0.5f, sy - ph * 0.5f, sx + pw * 0.5f, sy + ph * 0.5f);

                _fillPaint!.Color = palette.HudBg.WithAlpha(220);
                canvas.DrawRoundRect(pill, 3f, 3f, _fillPaint);

                _textPaint!.Color = highlighted ? palette.Text : palette.MutedText;
                float ty = sy - (m.Ascent + m.Descent) * 0.5f;
                canvas.DrawText(text, sx - tw * 0.5f, ty, _edgeCountFont, _textPaint);
            }
        }

        private void DrawNodeLabelsScreen(
            SKCanvas canvas,
            RenderSnapshot snap,
            SKRect visibleWorld,
            int visibleNodeCount,
            ThemePalette palette)
        {
            bool drawRegularLabels = (snap.Zoom * snap.NodeRadius >= 7f) || visibleNodeCount <= 80;
            _labelOccupancy.Clear();
            _labelPriorityNodes.Clear();

            var metrics = _nodeFont!.Metrics;
            float lineH = metrics.Descent - metrics.Ascent + 2f;

            // Pass 1：选中 / 悬停 / 搜索命中节点最高优先级绘制
            foreach (var n in snap.Nodes)
            {
                if (n.Position.X + n.Radius < visibleWorld.Left || n.Position.X - n.Radius > visibleWorld.Right ||
                    n.Position.Y + n.Radius < visibleWorld.Top || n.Position.Y - n.Radius > visibleWorld.Bottom)
                    continue;

                if (n.IsSelected || n.IsHovered || n.IsSearchMatch)
                {
                    DrawSingleNodeLabel(canvas, n, snap, palette, lineH, metrics.Ascent, forceDraw: true);
                }
                else if (drawRegularLabels)
                {
                    _labelPriorityNodes.Add(n);
                }
            }

            if (!drawRegularLabels || _labelPriorityNodes.Count == 0) return;

            // Pass 2：按连接权重降序绘制常规节点标签（热点节点优先占用屏幕空间，杜绝重叠糊成一团）
            _labelPriorityNodes.Sort((a, b) => b.Weight.CompareTo(a.Weight));
            foreach (var n in _labelPriorityNodes)
            {
                DrawSingleNodeLabel(canvas, n, snap, palette, lineH, metrics.Ascent, forceDraw: false);
            }
        }

        private void DrawSingleNodeLabel(
            SKCanvas canvas,
            RenderNode n,
            RenderSnapshot snap,
            ThemePalette palette,
            float lineH,
            float ascent,
            bool forceDraw)
        {
            float sx = n.Position.X * snap.Zoom + snap.PanX;
            float sy = (n.Position.Y + n.Radius) * snap.Zoom + snap.PanY + 3f;
            if (sx < -80f || sx > snap.ViewW + 80f || sy < -20f || sy > snap.ViewH + 20f)
                return;

            string text = EllipsizeText(n.Label, _nodeFont!, maxWidth: 124f);
            float tw = MeasureTextWidth(_nodeFont!, text);
            float left = sx - tw * 0.5f;
            float right = sx + tw * 0.5f;
            float top = sy;
            float bottom = sy + lineH;

            const float cellW = 42f;
            const float cellH = 15f;
            int gx0 = (int)MathF.Floor(left / cellW);
            int gx1 = (int)MathF.Floor(right / cellW);
            int gy0 = (int)MathF.Floor(top / cellH);
            int gy1 = (int)MathF.Floor(bottom / cellH);

            if (!forceDraw)
            {
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    for (int gy = gy0; gy <= gy1; gy++)
                    {
                        if (_labelOccupancy.Contains(PackCell(gx, gy)))
                            return;
                    }
                }
            }

            for (int gx = gx0; gx <= gx1; gx++)
            {
                for (int gy = gy0; gy <= gy1; gy++)
                    _labelOccupancy.Add(PackCell(gx, gy));
            }

            if (forceDraw)
            {
                var bgRect = new SKRect(left - 4f, top - 1f, right + 4f, bottom + 1f);
                _fillPaint!.Color = palette.HudBg.WithAlpha(225);
                canvas.DrawRoundRect(bgRect, 3f, 3f, _fillPaint);
            }

            byte alpha = n.IsDimmed ? (byte)64 : (byte)255;
            _textPaint!.Color = palette.Text.WithAlpha(alpha);
            canvas.DrawText(text, left, top - ascent, _nodeFont, _textPaint);
        }

        private void DrawBottomLeftHud(SKCanvas canvas, RenderSnapshot snap, ThemePalette palette)
        {
            if (snap.ViewW < 220f || snap.ViewH < 80f) return;

            string procText = snap.IsEn ? "Process" : "进程";
            string portText = snap.IsEn ? "Port" : "端口";
            string extText = snap.IsEn ? "External" : "外网";
            string zoomText = $"{MathF.Round(snap.Zoom * 100f):0}%";
            string countText = snap.IsEn
                ? $"{snap.TotalNodeCount}N · {snap.TotalEdgeCount}E"
                : $"{snap.TotalNodeCount} 节点 · {snap.TotalEdgeCount} 边";

            const float padX = 10f;
            const float barH = 26f;
            const float dotR = 4f;
            const float itemGap = 12f;

            float wProc = MeasureTextWidth(_hudFont!, procText);
            float wPort = MeasureTextWidth(_hudFont!, portText);
            float wExt = MeasureTextWidth(_hudFont!, extText);
            float wZoom = MeasureTextWidth(_hudFont!, zoomText);
            float wCount = MeasureTextWidth(_hudFont!, countText);

            float totalW = padX * 2f
                + (dotR * 2f + 5f + wProc) + itemGap
                + (dotR * 2f + 5f + wPort) + itemGap
                + (dotR * 2f + 5f + wExt) + itemGap
                + 9f + wZoom + itemGap
                + 9f + wCount;

            float barX = 12f;
            float barY = snap.ViewH - barH - 12f;
            var rect = new SKRect(barX, barY, barX + totalW, barY + barH);

            _fillPaint!.Color = palette.HudBg;
            canvas.DrawRoundRect(rect, 5f, 5f, _fillPaint);
            _strokePaint!.Color = palette.HudBorder;
            _strokePaint.StrokeWidth = 1f;
            canvas.DrawRoundRect(rect, 5f, 5f, _strokePaint);

            var m = _hudFont!.Metrics;
            float cy = barY + barH * 0.5f;
            float textY = cy - (m.Ascent + m.Descent) * 0.5f;
            float cx = barX + padX;

            cx = DrawLegendItem(canvas, cx, cy, textY, dotR, palette.ProcStroke, procText, wProc, palette.Text) + itemGap;
            cx = DrawLegendItem(canvas, cx, cy, textY, dotR, palette.PortStroke, portText, wPort, palette.Text) + itemGap;
            cx = DrawLegendItem(canvas, cx, cy, textY, dotR, palette.ExtStroke, extText, wExt, palette.Text) + itemGap;

            // 分隔竖线
            _strokePaint.Color = palette.GroupDivider;
            canvas.DrawLine(cx, barY + 6f, cx, barY + barH - 6f, _strokePaint);
            cx += 9f;

            _textPaint!.Color = palette.MutedText;
            canvas.DrawText(zoomText, cx, textY, _hudFont, _textPaint);
            cx += wZoom + itemGap;

            canvas.DrawLine(cx, barY + 6f, cx, barY + barH - 6f, _strokePaint);
            cx += 9f;

            canvas.DrawText(countText, cx, textY, _hudFont, _textPaint);
        }

        private float DrawLegendItem(
            SKCanvas canvas,
            float x,
            float cy,
            float textY,
            float dotR,
            SKColor dotColor,
            string label,
            float labelW,
            SKColor textColor)
        {
            _fillPaint!.Color = dotColor;
            canvas.DrawCircle(x + dotR, cy, dotR, _fillPaint);
            _textPaint!.Color = textColor;
            canvas.DrawText(label, x + dotR * 2f + 5f, textY, _hudFont!, _textPaint);
            return x + dotR * 2f + 5f + labelW;
        }

        private void DrawTooltip(
            SKCanvas canvas,
            TooltipData tip,
            float viewW,
            float viewH,
            ThemePalette palette)
        {
            const float padX = 12f;
            const float padY = 10f;
            const float lineGap = 4f;

            float titleW = MeasureTextWidth(_tooltipTitleFont!, tip.Title);
            float badgeTextW = MeasureTextWidth(_badgeFont!, tip.KindBadge);
            float badgeW = badgeTextW + 10f;
            float headerW = titleW + 10f + badgeW;

            float maxLineW = MathF.Max(headerW, MeasureTextWidth(_tooltipHintFont!, tip.Footer));
            foreach (var line in tip.Lines)
            {
                float lw = MeasureTextWidth(_tooltipBodyFont!, line);
                if (lw > maxLineW) maxLineW = lw;
            }

            float cardW = Math.Clamp(maxLineW + padX * 2f, 180f, MathF.Min(360f, viewW - 24f));
            float titleH = 18f;
            float bodyLineH = 16f;
            float footerH = 16f;
            float cardH = padY * 2f + titleH + 6f + tip.Lines.Count * (bodyLineH + lineGap) + 6f + footerH;

            // 自动避让视口边缘
            float x = tip.ScreenPos.X + 16f;
            float y = tip.ScreenPos.Y + 16f;
            if (x + cardW > viewW - 12f) x = tip.ScreenPos.X - cardW - 14f;
            if (y + cardH > viewH - 44f) y = tip.ScreenPos.Y - cardH - 14f;
            x = Math.Clamp(x, 12f, MathF.Max(12f, viewW - cardW - 12f));
            y = Math.Clamp(y, 12f, MathF.Max(12f, viewH - cardH - 12f));

            var rect = new SKRect(x, y, x + cardW, y + cardH);
            _fillPaint!.Color = palette.HudBg;
            canvas.DrawRoundRect(rect, 6f, 6f, _fillPaint);
            _strokePaint!.Color = palette.HudBorder;
            _strokePaint.StrokeWidth = 1f;
            canvas.DrawRoundRect(rect, 6f, 6f, _strokePaint);

            // 标题 + 类型徽章
            float curY = y + padY;
            var tm = _tooltipTitleFont!.Metrics;
            string clippedTitle = EllipsizeText(tip.Title, _tooltipTitleFont, cardW - padX * 2f - badgeW - 8f);
            _textPaint!.Color = palette.Text;
            canvas.DrawText(clippedTitle, x + padX, curY - tm.Ascent, _tooltipTitleFont, _textPaint);

            var badgeColor = tip.Kind switch
            {
                "port" => palette.PortStroke,
                "ext" => palette.ExtStroke,
                _ => palette.ProcStroke,
            };
            var badgeRect = new SKRect(x + cardW - padX - badgeW, curY, x + cardW - padX, curY + 16f);
            _fillPaint.Color = badgeColor.WithAlpha(36);
            canvas.DrawRoundRect(badgeRect, 3f, 3f, _fillPaint);
            _textPaint.Color = badgeColor;
            var bm = _badgeFont!.Metrics;
            canvas.DrawText(
                tip.KindBadge,
                badgeRect.Left + 5f,
                badgeRect.MidY - (bm.Ascent + bm.Descent) * 0.5f,
                _badgeFont,
                _textPaint);

            curY += titleH + 6f;

            // 正文信息行
            var bodym = _tooltipBodyFont!.Metrics;
            _textPaint.Color = palette.Text;
            float bodyMaxW = cardW - padX * 2f;
            foreach (var line in tip.Lines)
            {
                string clipped = EllipsizeText(line, _tooltipBodyFont, bodyMaxW);
                canvas.DrawText(clipped, x + padX, curY - bodym.Ascent, _tooltipBodyFont, _textPaint);
                curY += bodyLineH + lineGap;
            }

            // 底部分隔与交互提示
            _strokePaint.Color = palette.GroupDivider;
            _strokePaint.StrokeWidth = 1f;
            canvas.DrawLine(x + padX, curY + 1f, x + cardW - padX, curY + 1f, _strokePaint);
            curY += 6f;

            var hm = _tooltipHintFont!.Metrics;
            _textPaint.Color = palette.MutedText;
            string clippedFooter = EllipsizeText(tip.Footer, _tooltipHintFont, bodyMaxW);
            canvas.DrawText(clippedFooter, x + padX, curY - hm.Ascent, _tooltipHintFont, _textPaint);
        }

        private static int QuantizeWidthBucket(int count) => count switch
        {
            <= 1 => 0,
            <= 4 => 1,
            <= 12 => 2,
            _ => 3,
        };

        private static bool RectIntersects(SKRect a, SKRect b) =>
            a.Right >= b.Left && a.Left <= b.Right && a.Bottom >= b.Top && a.Top <= b.Bottom;

        private static long PackCell(int gx, int gy) => ((long)gx << 32) | (uint)gy;

        private static float MeasureTextWidth(SKFont font, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            int count = font.CountGlyphs(text);
            if (count <= 0) return 0f;
            Span<ushort> glyphs = count <= 256 ? stackalloc ushort[count] : new ushort[count];
            font.GetGlyphs(text, glyphs);
            return font.MeasureText(glyphs);
        }

        private static string EllipsizeText(string text, SKFont font, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 0f) return string.Empty;
            if (MeasureTextWidth(font, text) <= maxWidth) return text;

            const string ellipsis = "…";
            float ellW = MeasureTextWidth(font, ellipsis);
            if (ellW >= maxWidth) return ellipsis;

            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (MeasureTextWidth(font, text.Substring(0, mid)) + ellW <= maxWidth)
                    lo = mid;
                else
                    hi = mid - 1;
            }

            return lo <= 0 ? ellipsis : text.Substring(0, lo) + ellipsis;
        }
    }

    private readonly record struct ThemePalette(
        SKColor CanvasBg,
        SKColor DotGrid,
        SKColor GroupBg,
        SKColor CollapsedGroupBg,
        SKColor GroupBorder,
        SKColor GroupDivider,
        SKColor GroupHeaderText,
        SKColor GroupBadgeBg,
        SKColor ProcFill,
        SKColor ProcStroke,
        SKColor PortFill,
        SKColor PortStroke,
        SKColor ExtFill,
        SKColor ExtStroke,
        SKColor InternalEdge,
        SKColor ExternalEdge,
        SKColor FocusAccent,
        SKColor SearchAccent,
        SKColor Text,
        SKColor MutedText,
        SKColor HudBg,
        SKColor HudBorder)
    {
        public static readonly ThemePalette Dark = new(
            CanvasBg: SKColor.Parse("#141517"),
            DotGrid: SKColor.Parse("#23262B"),
            GroupBg: SKColor.Parse("#1B1D20"),
            CollapsedGroupBg: SKColor.Parse("#212429"),
            GroupBorder: SKColor.Parse("#2E3238"),
            GroupDivider: SKColor.Parse("#282C32"),
            GroupHeaderText: SKColor.Parse("#D4D8DF"),
            GroupBadgeBg: SKColor.Parse("#282C33"),
            ProcFill: SKColor.Parse("#1F2D3D"),
            ProcStroke: SKColor.Parse("#7DA7D9"),
            PortFill: SKColor.Parse("#1B2D23"),
            PortStroke: SKColor.Parse("#6BBF8A"),
            ExtFill: SKColor.Parse("#341F21"),
            ExtStroke: SKColor.Parse("#D66B6B"),
            InternalEdge: SKColor.Parse("#6085B0"),
            ExternalEdge: SKColor.Parse("#C06868"),
            FocusAccent: SKColor.Parse("#7DA7D9"),
            SearchAccent: SKColor.Parse("#D4A359"),
            Text: SKColor.Parse("#EAECEF"),
            MutedText: SKColor.Parse("#9AA0AA"),
            HudBg: new SKColor(0x1D, 0x20, 0x24, 240),
            HudBorder: SKColor.Parse("#343942"));

        public static readonly ThemePalette Light = new(
            CanvasBg: SKColor.Parse("#FAFAFB"),
            DotGrid: SKColor.Parse("#E3E6EC"),
            GroupBg: SKColor.Parse("#F1F2F4"),
            CollapsedGroupBg: SKColor.Parse("#E7E9ED"),
            GroupBorder: SKColor.Parse("#D2D6DD"),
            GroupDivider: SKColor.Parse("#DCDFE5"),
            GroupHeaderText: SKColor.Parse("#1E2128"),
            GroupBadgeBg: SKColor.Parse("#E2E5EB"),
            ProcFill: SKColor.Parse("#DCE6F2"),
            ProcStroke: SKColor.Parse("#2B5B8C"),
            PortFill: SKColor.Parse("#E2F2E9"),
            PortStroke: SKColor.Parse("#2E7D52"),
            ExtFill: SKColor.Parse("#F8E2E2"),
            ExtStroke: SKColor.Parse("#B83B3B"),
            InternalEdge: SKColor.Parse("#4B75A3"),
            ExternalEdge: SKColor.Parse("#B84A4A"),
            FocusAccent: SKColor.Parse("#2B5B8C"),
            SearchAccent: SKColor.Parse("#A66D1F"),
            Text: SKColor.Parse("#181A1E"),
            MutedText: SKColor.Parse("#525864"),
            HudBg: new SKColor(0xFF, 0xFF, 0xFF, 244),
            HudBorder: SKColor.Parse("#D2D6DD"));
    }
}
