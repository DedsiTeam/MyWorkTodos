using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private static SolidColorBrush BrushOf(uint rgb) =>
        new(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private readonly SolidColorBrush _accent = BrushOf(0x7959E4);
    private readonly SolidColorBrush _transparent = new(Microsoft.UI.Colors.Transparent);
    private sealed record CometVisual(
        Point Start, Point End, double Phase, bool Reverse, double TailFrac,
        Line Tail, Ellipse Halo, TranslateTransform HaloTx,
        Ellipse Core, TranslateTransform CoreTx, double HaloSize, double CoreSize);

    private sealed class NodeVisual(Grid root)
    {
        public Grid Root { get; } = root;
        public CanvasElement? LastElement;
        public bool LastSelected;
        public double LastStroke = -1;
        public string? LastShapeKey;
        public double LastW = -1, LastH = -1;
        public int LastZ = int.MinValue;
    }

    private readonly Dictionary<string, NodeVisual> _visible = [];
    private readonly Dictionary<string, (Point Start, Point End)> _segments = [];
    private readonly List<Line> _animatedLines = [];
    private readonly List<CometVisual> _comets = [];
    private readonly HashSet<(string From, string To)> _linkPairs = [];
    private readonly DispatcherTimer _flowTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private double _flowOffset;
    private double _cometPhase;
    private (int Columns, int Rows) _grid;
    private readonly CompositeTransform _gridOffset = new();

    private static void Place(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
    }

    private void SurfaceChanged(object sender, SizeChangedEventArgs e)
    {
        Surface.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        Render();
    }

    private void DrawDots()
    {
        var step = 24 * _view.Zoom;
        while (step < 17) step *= 2;
        while (step > 34) step /= 2;
        // 按最小间距覆盖视口，缩放时只变换点阵，避免每次滚轮事件重建几何对象。
        int columns = (int)Math.Ceiling(Surface.ActualWidth / 17) + 3;
        int rows = (int)Math.Ceiling(Surface.ActualHeight / 17) + 3;
        if (_grid != (columns, rows))
        {
            _grid = (columns, rows);
            var geometry = new GeometryGroup();
            for (int x = 0; x < columns; x++)
                for (int y = 0; y < rows; y++)
                    geometry.Children.Add(new EllipseGeometry
                    {
                        Center = new Point(x * 24, y * 24), RadiusX = 1, RadiusY = 1
                    });
            Dots.Data = geometry;
            Dots.RenderTransform = _gridOffset;
        }
        _gridOffset.ScaleX = _gridOffset.ScaleY = step / 24;
        _gridOffset.TranslateX = _view.X % step - step;
        _gridOffset.TranslateY = _view.Y % step - step;
    }

    private void Render()
    {
        if (Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0) return;
        DrawDots();
        WorldTransform.TranslateX = _view.X;
        WorldTransform.TranslateY = _view.Y;
        WorldTransform.ScaleX = WorldTransform.ScaleY = _view.Zoom;
        ZoomLabel.Content = $"{_view.Zoom:P0}".Replace(" ", "");
        Welcome.Visibility = _items.Count == 0 && ActiveTool == "Select" ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = _undo.Count != 0;
        RedoButton.IsEnabled = _redo.Count != 0;
        DeleteButton.IsEnabled = _selected.Any(id => _items.TryGetValue(id, out var el) && !el.Locked);
        EditButton.IsEnabled = SingleEditable != null;
        ExportButton.IsEnabled = _items.Values.Any(i => i.Kind != ElementKind.Arrow);
        Hint.Text = ActiveTool switch
        {
            "Pan" when _spaceHeld && _tool != "Pan" => "拖动平移 · 松开空格恢复原工具",
            "Pan" => "拖动平移 · V 切回选择",
            "Select" when _pointer != null && _gesture == Gesture.Connect => "拖到目标元素上松开即可连线 · Esc 取消",
            "Select" => "",
            "Shape" => $"点击或拖动绘制【{CanvasShapes.Get(_activeShapeType).Name}】· 按住 Shift 等比绘制 · Esc 取消",
            _ => "点击画布放置元素 · Esc 取消"
        };
        HintPanel.Visibility = Hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var selectedNodes = SelectedNodes();
        var unlockedCount = selectedNodes.Count(n => !n.Locked);
        ArrangePanel.Visibility = ActiveTool == "Select" && _pointer == null && !HasActiveDrawerDrag && unlockedCount >= 2
            ? Visibility.Visible : Visibility.Collapsed;
        EvenX.IsEnabled = EvenY.IsEnabled = unlockedCount >= 3;
        SpacingTip.Visibility = unlockedCount < 3 ? Visibility.Visible : Visibility.Collapsed;

        _segments.Clear();
        _animatedLines.Clear();
        _comets.Clear();
        _linkPairs.Clear();
        Links.Children.Clear();
        foreach (var item in _items.Values)
            if (item.Kind == ElementKind.Arrow && item.From != null && item.To != null)
                _linkPairs.Add((item.From, item.To));
        foreach (var item in _items.Values)
            if (item.Kind == ElementKind.Arrow) DrawLink(item);
        if (_animatedLines.Count > 0 || _comets.Count > 0)
        {
            UpdateCometPositions();
            if (!_flowTimer.IsEnabled) _flowTimer.Start();
        }
        else if (_flowTimer.IsEnabled)
        {
            _flowTimer.Stop();
        }
        UpdateStylePanel(selectedNodes);

        var keep = new HashSet<string>();
        int order = 0;
        foreach (var item in OrderedNodes())
        {
            var p = Screen(item.X, item.Y);
            if (p.X > Surface.ActualWidth || p.Y > Surface.ActualHeight ||
                p.X + item.Width * _view.Zoom < 0 || p.Y + item.Height * _view.Zoom < 0) continue;
            keep.Add(item.Id);
            if (!_visible.TryGetValue(item.Id, out var visual))
            {
                Grid root;
                if (item.Kind == ElementKind.Image)
                {
                    var imgBorder = new Border
                    {
                        CornerRadius = new(8),
                        Child = new Image { Stretch = Stretch.Fill }
                    };
                    root = new Grid { Children = { imgBorder } };
                }
                else if (item.Kind == ElementKind.Todo)
                {
                    root = CreateTodoCardVisual();
                }
                else if (item.Kind == ElementKind.Container || item.Kind == ElementKind.Ddd)
                {
                    root = new Grid();
                }
                else
                {
                    UIElement bg = IsShape(item.Kind)
                        ? new Microsoft.UI.Xaml.Shapes.Path()
                        : new Border();
                    var label = new TextBlock { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
                    root = new Grid { Children = { bg, label } };
                }
                visual = new NodeVisual(root);
                Nodes.Children.Add(root);
                _visible.Add(item.Id, visual);
            }

            var container = visual.Root;
            int z = order++;
            if (visual.LastZ != z)
            {
                Canvas.SetZIndex(container, z);
                visual.LastZ = z;
            }

            var selected = _selected.Contains(item.Id) || item.Id == _connectTargetId;
            var baseStroke = EffectiveNodeStrokeWidth(item);
            var strokeThickness = Math.Min(12, Math.Max(baseStroke, (selected ? 2 : 1) / _view.Zoom));

            // 脏检查快路径：元素、选中态与线宽未变化时直接跳过（平移/缩放纯走 GPU WorldTransform）
            if (ReferenceEquals(visual.LastElement, item) &&
                visual.LastSelected == selected &&
                Math.Abs(visual.LastStroke - strokeThickness) < 0.01)
            {
                continue;
            }

            if (visual.LastElement == null || visual.LastElement.X != item.X || visual.LastElement.Y != item.Y)
                Place(container, item.X, item.Y);
            if (visual.LastElement == null || visual.LastElement.Width != item.Width || visual.LastElement.Height != item.Height)
            {
                container.Width = item.Width;
                container.Height = item.Height;
            }

            var borderBrush = EffectiveBorderBrush(item, selected);

            if (item.Kind == ElementKind.Image && container.Children[0] is Border imgBox)
            {
                imgBox.BorderBrush = borderBrush;
                imgBox.BorderThickness = new(strokeThickness);
                if (imgBox.Child is Image imgEl)
                {
                    var src = CachedBitmapImage(item.ImagePath);
                    if (!ReferenceEquals(imgEl.Source, src)) imgEl.Source = src;
                }
            }
            else if (item.Kind == ElementKind.Todo)
            {
                UpdateTodoCardVisual(container, item, borderBrush, strokeThickness);
            }
            else if (item.Kind == ElementKind.Container)
            {
                RenderContainerVisual(container, item, borderBrush, strokeThickness);
            }
            else if (item.Kind == ElementKind.Ddd)
            {
                RenderDddCardVisual(container, item, borderBrush, strokeThickness);
            }
            else
            {
                var text = (TextBlock)container.Children[1];
                var plain = item.Kind == ElementKind.Text;
                var shape = IsShape(item.Kind);
                var fillBrush = EffectiveFillBrush(item);

                if (container.Children[0] is Border border)
                {
                    border.CornerRadius = new(10);
                    border.Background = fillBrush;
                    border.BorderBrush = borderBrush;
                    border.BorderThickness = new(strokeThickness);
                }
                else if (container.Children[0] is Microsoft.UI.Xaml.Shapes.Path path)
                {
                    var def = CanvasShapes.Resolve(item);
                    if (visual.LastShapeKey != def.Key || visual.LastW != item.Width || visual.LastH != item.Height)
                    {
                        path.Width = item.Width;
                        path.Height = item.Height;
                        path.Data = CanvasShapes.BuildXamlGeometry(def.Key, item.Width, item.Height);
                        visual.LastShapeKey = def.Key;
                        visual.LastW = item.Width;
                        visual.LastH = item.Height;
                    }
                    path.Fill = def.IsOpenStroke ? _transparent : fillBrush;
                    path.Stroke = borderBrush;
                    path.StrokeThickness = strokeThickness;
                }

                text.Margin = shape
                    ? CanvasShapes.TextPadding(CanvasShapes.Resolve(item).Key, item.Width, item.Height)
                    : new(plain ? 6 : 12);
                text.Text = item.Text;
                text.FontSize = EffectiveFontSize(item);
                text.FontFamily = EffectiveFontFamily(item);
                text.FontWeight = item.Bold ? FontWeights.Bold : FontWeights.Normal;
                text.Foreground = EffectiveTextBrush(item);
                text.TextAlignment = EffectiveTextAlign(item);
                text.VerticalAlignment = EffectiveVerticalAlign(item);
            }

            visual.LastElement = item;
            visual.LastSelected = selected;
            visual.LastStroke = strokeThickness;
        }
        foreach (var id in _visible.Keys.Except(keep).ToList())
        {
            Nodes.Children.Remove(_visible[id].Root);
            _visible.Remove(id);
        }
        Handles.Children.Clear();
        if (_pointer == null && !HasActiveDrawerDrag && ActiveTool == "Select")
        {
            // 若选中了同一编组的多个元素，绘制虚线外框提示编组范围
            if (IsSingleGroup(selectedNodes))
            {
                var gtl = Screen(selectedNodes.Min(n => n.X), selectedNodes.Min(n => n.Y));
                var gbr = Screen(selectedNodes.Max(n => n.X + n.Width), selectedNodes.Max(n => n.Y + n.Height));
                var frame = new Rectangle
                {
                    Width = Math.Max(4, gbr.X - gtl.X + 12),
                    Height = Math.Max(4, gbr.Y - gtl.Y + 12),
                    RadiusX = 8, RadiusY = 8,
                    Stroke = _accent,
                    StrokeThickness = 1.4,
                    StrokeDashArray = [5, 4],
                    Opacity = 0.72
                };
                Place(frame, gtl.X - 6, gtl.Y - 6);
                Handles.Children.Add(frame);
            }

            if (SingleNode is { } node && keep.Contains(node.Id))
            {
                if (!node.Locked) RenderHandles(node);
                RenderPorts(node);
            }
            if (_hoverNodeId != null && _hoverNodeId != SingleNode?.Id &&
                keep.Contains(_hoverNodeId) && _items.TryGetValue(_hoverNodeId, out var hovered))
            {
                RenderPorts(hovered);
            }

            // 为已锁定的选中元素在右上角显示小锁徽章
            foreach (var lockedNode in selectedNodes.Where(n => n.Locked && keep.Contains(n.Id)))
            {
                var tr = Screen(lockedNode.X + lockedNode.Width, lockedNode.Y);
                var badge = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new(11),
                    Background = CachedBrush("#F2EFFD"),
                    BorderBrush = _accent, BorderThickness = new(1.2),
                    Child = new FontIcon { Glyph = "\uE72E", FontSize = 11, Foreground = _accent }
                };
                Place(badge, tr.X - 11, tr.Y - 11);
                Handles.Children.Add(badge);
            }
        }
        if (_pointer != null && _gesture == Gesture.Connect)
            RenderConnectPreview();
        RenderGuides();
    }

    private Point[] PortPoints(CanvasElement node)
    {
        var tl = Screen(node.X, node.Y);
        var br = Screen(node.X + node.Width, node.Y + node.Height);
        double cx = (tl.X + br.X) / 2;
        double cy = (tl.Y + br.Y) / 2;
        const double offset = 18;
        return
        [
            new(cx, tl.Y - offset),
            new(br.X + offset, cy),
            new(cx, br.Y + offset),
            new(tl.X - offset, cy)
        ];
    }

    private void RenderPorts(CanvasElement node)
    {
        var ports = PortPoints(node);
        for (int i = 0; i < ports.Length; i++)
        {
            bool hot = node.Id == _hoverPortNodeId && i == _hoverPortIndex;
            double d = hot ? 12 : 9;
            var dot = new Ellipse
            {
                Width = d, Height = d,
                Fill = hot ? _accent : CachedBrush("#EDE8FD"),
                Stroke = _accent,
                StrokeThickness = 1.6
            };
            Place(dot, ports[i].X - d / 2, ports[i].Y - d / 2);
            Handles.Children.Add(dot);
        }
    }

    private void RenderConnectPreview()
    {
        if (_source == null || !_items.TryGetValue(_source, out var src)) return;
        Point p, q;
        if (_connectTargetId != null && _items.TryGetValue(_connectTargetId, out var dst))
        {
            var dx = dst.X - src.X + (dst.Width - src.Width) / 2;
            var dy = dst.Y - src.Y + (dst.Height - src.Height) / 2;
            if (Math.Abs(dx) <= (src.Width + dst.Width) / 2 && Math.Abs(dy) <= (src.Height + dst.Height) / 2) return;
            p = Screen(Edge(src, dx, dy).X, Edge(src, dx, dy).Y);
            q = Screen(Edge(dst, -dx, -dy).X, Edge(dst, -dx, -dy).Y);
        }
        else
        {
            var targetWorld = World(_connectEnd);
            var dx = targetWorld.X - (src.X + src.Width / 2);
            var dy = targetWorld.Y - (src.Y + src.Height / 2);
            if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) return;
            p = Screen(Edge(src, dx, dy).X, Edge(src, dx, dy).Y);
            q = _connectEnd;
        }

        var line = new Line
        {
            X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y,
            Stroke = _accent, StrokeThickness = 2.2,
            StrokeDashArray = [5, 3]
        };
        Handles.Children.Add(line);

        var angle = Math.Atan2(q.Y - p.Y, q.X - p.X);
        const double wingLen = 12;
        Point Wing(double offset) =>
            new(q.X - wingLen * Math.Cos(angle + offset), q.Y - wingLen * Math.Sin(angle + offset));
        Handles.Children.Add(new Polygon
        {
            Fill = _accent,
            Points = new PointCollection { q, Wing(-0.45), Wing(0.45) }
        });
    }

    private void RenderHandles(CanvasElement node)
    {
        var tl = Screen(node.X, node.Y);
        var br = Screen(node.X + node.Width, node.Y + node.Height);
        double cx = (tl.X + br.X) / 2;
        double cy = (tl.Y + br.Y) / 2;
        double sw = br.X - tl.X;
        double sh = br.Y - tl.Y;

        void AddHandle(double x, double y, double w, double h, double radius)
        {
            var rect = new Rectangle
            {
                Width = w, Height = h, RadiusX = radius, RadiusY = radius,
                Fill = CachedBrush("#FFFFFF"),
                Stroke = _accent,
                StrokeThickness = 1.8
            };
            Place(rect, x - w / 2, y - h / 2);
            Handles.Children.Add(rect);
        }

        // 四角手柄
        AddHandle(tl.X, tl.Y, 10, 10, 3);
        AddHandle(br.X, tl.Y, 10, 10, 3);
        AddHandle(tl.X, br.Y, 10, 10, 3);
        AddHandle(br.X, br.Y, 10, 10, 3);

        // 四边中点手柄（尺寸太小时隐藏，避免挤在一起）
        if (sw >= 42)
        {
            AddHandle(cx, tl.Y, 14, 6, 3);
            AddHandle(cx, br.Y, 14, 6, 3);
        }
        if (sh >= 42)
        {
            AddHandle(tl.X, cy, 6, 14, 3);
            AddHandle(br.X, cy, 6, 14, 3);
        }
    }

    // 计算中心连线与元素边缘（矩形/椭圆/菱形/三角形）的交点，避免箭头被目标卡片盖住。
    private static Point Edge(CanvasElement node, double dx, double dy)
    {
        double cx = node.X + node.Width / 2;
        double cy = node.Y + node.Height / 2;
        var shapeKey = IsShape(node.Kind) ? CanvasShapes.Resolve(node).Key : "";
        if (shapeKey is "triangle" or "triangle_down")
        {
            Point[] verts = shapeKey == "triangle"
                ? [new(cx, node.Y), new(node.X + node.Width, node.Y + node.Height), new(node.X, node.Y + node.Height)]
                : [new(node.X, node.Y), new(node.X + node.Width, node.Y), new(cx, node.Y + node.Height)];
            double bestT = double.PositiveInfinity;
            for (int i = 0; i < 3; i++)
            {
                var p1 = verts[i];
                var p2 = verts[(i + 1) % 3];
                double sx = p2.X - p1.X, sy = p2.Y - p1.Y;
                double denom2 = dx * sy - dy * sx;
                if (Math.Abs(denom2) < 1e-6) continue;
                double tRay = ((p1.X - cx) * sy - (p1.Y - cy) * sx) / denom2;
                double uSeg = ((p1.X - cx) * dy - (p1.Y - cy) * dx) / denom2;
                if (tRay > 0 && uSeg >= -1e-4 && uSeg <= 1 + 1e-4 && tRay < bestT)
                    bestT = tRay;
            }
            if (double.IsFinite(bestT))
                return new(cx + dx * bestT, cy + dy * bestT);
        }

        double nx = Math.Abs(dx) / Math.Max(1, node.Width);
        double ny = Math.Abs(dy) / Math.Max(1, node.Height);
        double denom = shapeKey switch
        {
            "ellipse" => double.Hypot(nx, ny),
            "diamond" => nx + ny,
            _ => Math.Max(nx, ny)
        };
        double t = 0.5 / Math.Max(1e-6, denom);
        return new(cx + dx * t, cy + dy * t);
    }

    private void DrawLink(CanvasElement link)
    {
        if (link.From == null || link.To == null ||
            !_items.TryGetValue(link.From, out var a) || !_items.TryGetValue(link.To, out var b)) return;
        var dx = b.X - a.X + (b.Width - a.Width) / 2;
        var dy = b.Y - a.Y + (b.Height - a.Height) / 2;
        if (Math.Abs(dx) <= (a.Width + b.Width) / 2 && Math.Abs(dy) <= (a.Height + b.Height) / 2) return;
        var start = Edge(a, dx, dy);
        var end = Edge(b, -dx, -dy);
        var p = Screen(start.X, start.Y);
        var q = Screen(end.X, end.Y);

        // 若两个元素之间存在反向连线，沿法线方向微微错开，避免重叠（O(1) 哈希查表）
        bool hasReverse = _linkPairs.Contains((link.To, link.From));
        if (hasReverse)
        {
            var len = double.Hypot(q.X - p.X, q.Y - p.Y);
            if (len > 1)
            {
                double ox = -(q.Y - p.Y) / len * 9;
                double oy = (q.X - p.X) / len * 9;
                p = new(p.X + ox, p.Y + oy);
                q = new(q.X + ox, q.Y + oy);
            }
        }

        if (Math.Max(p.X, q.X) < 0 || Math.Max(p.Y, q.Y) < 0 ||
            Math.Min(p.X, q.X) > Surface.ActualWidth || Math.Min(p.Y, q.Y) > Surface.ActualHeight) return;
        _segments.Add(link.Id, (p, q));
        var selected = _selected.Contains(link.Id);
        var brush = selected ? _accent : EffectiveArrowBrush(link);
        var baseWidth = link.StrokeWidth ?? 2;
        var strokeWidth = selected ? baseWidth + 1 : baseWidth;
        if (link.Animated)
        {
            if (!link.Dashed)
            {
                Links.Children.Add(new Line
                {
                    X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y,
                    Stroke = brush, StrokeThickness = strokeWidth,
                    Opacity = 0.22
                });
            }
            var flow = new Line
            {
                X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y,
                Stroke = brush, StrokeThickness = strokeWidth,
                Opacity = 0.55,
                StrokeDashArray = [6, 6],
                StrokeDashCap = PenLineCap.Round,
                StrokeDashOffset = _flowOffset
            };
            Links.Children.Add(flow);
            _animatedLines.Add(flow);

            var len = double.Hypot(q.X - p.X, q.Y - p.Y);
            if (len >= 24)
            {
                int count = Math.Clamp((int)(len / 140), 1, 3);
                double tailFrac = Math.Clamp(56 / len, 0.12, 0.38);
                var glowColor = brush.Color;
                var tailStart = Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B);
                var tailEnd = Color.FromArgb(235, glowColor.R, glowColor.G, glowColor.B);
                var haloCenter = Color.FromArgb(145, glowColor.R, glowColor.G, glowColor.B);
                double haloSize = strokeWidth * 5 + 8;
                double coreSize = strokeWidth * 1.6 + 4;

                for (int i = 0; i < count; i++)
                {
                    bool reverse = link.Bidirectional && i % 2 == 1;
                    double dirX = reverse ? p.X - q.X : q.X - p.X;
                    double dirY = reverse ? p.Y - q.Y : q.Y - p.Y;
                    var tailBrush = new LinearGradientBrush
                    {
                        StartPoint = new Point(dirX >= 0 ? 0 : 1, dirY >= 0 ? 0 : 1),
                        EndPoint = new Point(dirX >= 0 ? 1 : 0, dirY >= 0 ? 1 : 0),
                        GradientStops =
                        {
                            new GradientStop { Color = tailStart, Offset = 0 },
                            new GradientStop { Color = tailEnd, Offset = 1 }
                        }
                    };
                    var tail = new Line
                    {
                        Stroke = tailBrush,
                        StrokeThickness = strokeWidth + 1.4,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round
                    };
                    var haloBrush = new RadialGradientBrush
                    {
                        GradientStops =
                        {
                            new GradientStop { Color = haloCenter, Offset = 0 },
                            new GradientStop { Color = tailStart, Offset = 1 }
                        }
                    };
                    var haloTx = new TranslateTransform();
                    var halo = new Ellipse
                    {
                        Width = haloSize, Height = haloSize, Fill = haloBrush,
                        RenderTransform = haloTx
                    };
                    var coreTx = new TranslateTransform();
                    var core = new Ellipse
                    {
                        Width = coreSize, Height = coreSize,
                        Fill = CachedBrush("#FFFFFF"),
                        Stroke = brush,
                        StrokeThickness = 1.5,
                        RenderTransform = coreTx
                    };
                    Links.Children.Add(tail);
                    Links.Children.Add(halo);
                    Links.Children.Add(core);
                    _comets.Add(new CometVisual(p, q, (double)i / count, reverse, tailFrac,
                        tail, halo, haloTx, core, coreTx, haloSize, coreSize));
                }
            }
        }
        else
        {
            var line = new Line
            {
                X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y,
                Stroke = brush, StrokeThickness = strokeWidth
            };
            if (link.Dashed) line.StrokeDashArray = [6, 4];
            Links.Children.Add(line);
        }

        var angle = Math.Atan2(q.Y - p.Y, q.X - p.X);
        var wingLen = 10 + baseWidth;
        Point Wing(Point tip, double dir, double offset) =>
            new(tip.X - wingLen * Math.Cos(dir + offset), tip.Y - wingLen * Math.Sin(dir + offset));
        Links.Children.Add(new Polygon
        {
            Fill = brush,
            Points = new PointCollection { q, Wing(q, angle, -0.45), Wing(q, angle, 0.45) }
        });
        if (link.Bidirectional)
        {
            var rev = angle + Math.PI;
            Links.Children.Add(new Polygon
            {
                Fill = brush,
                Points = new PointCollection { p, Wing(p, rev, -0.45), Wing(p, rev, 0.45) }
            });
        }

        if (!string.IsNullOrWhiteSpace(link.Text))
        {
            var label = new Border
            {
                Background = CachedBrush("#FCFCFE"),
                BorderBrush = selected ? _accent : (Brush)Application.Current.Resources["CardBorderBrush"],
                BorderThickness = new(1),
                CornerRadius = new(6),
                Padding = new(7, 2, 7, 3),
                Child = new TextBlock
                {
                    Text = link.Text,
                    FontSize = 12,
                    Foreground = brush,
                    MaxWidth = 180,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center
                }
            };
            label.Measure(new Size(220, 120));
            var midX = (p.X + q.X) / 2;
            var midY = (p.Y + q.Y) / 2;
            Place(label, midX - label.DesiredSize.Width / 2, midY - label.DesiredSize.Height / 2);
            Links.Children.Add(label);
        }
    }

    private void UpdateCometPositions()
    {
        foreach (var c in _comets)
        {
            double t = (_cometPhase + c.Phase) % 1.0;
            var a = c.Reverse ? c.End : c.Start;
            var b = c.Reverse ? c.Start : c.End;
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;

            double tHead = t;
            double tTail = Math.Max(0, t - c.TailFrac);
            double hx = a.X + dx * tHead;
            double hy = a.Y + dy * tHead;
            double tx = a.X + dx * tTail;
            double ty = a.Y + dy * tTail;

            // 首尾平滑淡入淡出，避免光点在端点突兀闪现
            double fade = Math.Min(1.0, Math.Min(t / 0.12, (1.0 - t) / 0.12));
            c.Tail.X1 = tx; c.Tail.Y1 = ty;
            c.Tail.X2 = hx; c.Tail.Y2 = hy;
            c.Tail.Opacity = fade;

            c.HaloTx.X = hx - c.HaloSize / 2;
            c.HaloTx.Y = hy - c.HaloSize / 2;
            c.Halo.Opacity = fade;
            c.CoreTx.X = hx - c.CoreSize / 2;
            c.CoreTx.Y = hy - c.CoreSize / 2;
            c.Core.Opacity = fade;
        }
    }
}
