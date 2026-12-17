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

    private readonly SolidColorBrush[] Palette =
    [
        BrushOf(0xFFF0AA), BrushOf(0xC9F3DF), BrushOf(0xD5E9FF),
        BrushOf(0xE9DFFF), BrushOf(0xFFDAD2), BrushOf(0xEEF0F5)
    ];
    private readonly SolidColorBrush[] _ink =
    [
        BrushOf(0x936212), BrushOf(0x197456), BrushOf(0x2669BC),
        BrushOf(0x7144BF), BrushOf(0xBF4737), BrushOf(0x252634)
    ];
    private readonly SolidColorBrush _accent = BrushOf(0x7959E4);
    private readonly SolidColorBrush _line = BrushOf(0x81869B);
    private readonly SolidColorBrush _transparent = new(Microsoft.UI.Colors.Transparent);
    private readonly Dictionary<string, Border> _visible = [];
    private readonly Dictionary<string, (Point Start, Point End)> _segments = [];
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
        ZoomLabel.Content = $"{_view.Zoom:P0}".Replace(" ", "");
        Welcome.Visibility = _items.Count == 0 && ActiveTool == "Select" ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = _undo.Count != 0;
        RedoButton.IsEnabled = _redo.Count != 0;
        DeleteButton.IsEnabled = _selected.Count > 0;
        EditButton.IsEnabled = SingleNode != null;
        Hint.Text = ActiveTool switch
        {
            "Arrow" => _source == null ? "点击起点元素，再点击终点元素" : "点击终点元素 · Esc 取消",
            "Pan" when _spaceHeld && _tool != "Pan" => "拖动平移 · 松开空格恢复原工具",
            "Pan" => "拖动平移 · V 切回选择",
            "Select" => "",
            _ => "点击画布放置元素 · Esc 取消"
        };
        HintPanel.Visibility = Hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var count = _selected.Count(id => _items[id].Kind != ElementKind.Arrow);
        ArrangePanel.Visibility = ActiveTool == "Select" && _pointer == null && count >= 2
            ? Visibility.Visible : Visibility.Collapsed;
        EvenX.IsEnabled = EvenY.IsEnabled = count >= 3;
        SpacingTip.Visibility = count < 3 ? Visibility.Visible : Visibility.Collapsed;

        _segments.Clear();
        Links.Children.Clear();
        var keep = new HashSet<string>();
        int order = 0;
        foreach (var item in _items.Values)
        {
            if (item.Kind == ElementKind.Arrow) { DrawLink(item); continue; }
            var p = Screen(item.X, item.Y);
            if (p.X > Surface.ActualWidth || p.Y > Surface.ActualHeight ||
                p.X + item.Width * _view.Zoom < 0 || p.Y + item.Height * _view.Zoom < 0) continue;
            keep.Add(item.Id);
            if (!_visible.TryGetValue(item.Id, out var box))
            {
                box = new Border
                {
                    Child = new TextBlock { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis },
                    RenderTransform = new ScaleTransform()
                };
                Nodes.Children.Add(box);
                _visible.Add(item.Id, box);
            }
            Canvas.SetZIndex(box, order++);
            Place(box, p.X, p.Y);
            var scale = (ScaleTransform)box.RenderTransform;
            scale.ScaleX = scale.ScaleY = _view.Zoom;
            var text = (TextBlock)box.Child;
            var plain = item.Kind == ElementKind.Text;
            var shape = item.Kind == ElementKind.Rectangle;
            var selected = _selected.Contains(item.Id);
            box.Width = item.Width;
            box.Height = item.Height;
            box.CornerRadius = new(shape ? 5 : 10);
            box.Background = plain ? _transparent : Palette[item.Color];
            box.BorderBrush = selected ? _accent : shape ? _ink[item.Color] : _transparent;
            box.BorderThickness = new(Math.Min(6, (selected ? 2 : 1) / _view.Zoom));
            box.Padding = new(plain ? 6 : 12);
            text.Text = item.Text;
            text.FontSize = plain ? 21 : 16;
            text.Foreground = plain ? _ink[item.Color] : _ink[5];
            text.TextAlignment = shape ? TextAlignment.Center : TextAlignment.Left;
            text.VerticalAlignment = shape ? VerticalAlignment.Center : VerticalAlignment.Top;
        }
        foreach (var id in _visible.Keys.Except(keep).ToList())
        {
            Nodes.Children.Remove(_visible[id]);
            _visible.Remove(id);
        }
        Handle.Visibility = Visibility.Collapsed;
        if (SingleNode is { } node && keep.Contains(node.Id))
        {
            var p = Screen(node.X + node.Width, node.Y + node.Height);
            Place(Handle, p.X - 6, p.Y - 6);
            Handle.Visibility = Visibility.Visible;
        }
    }

    // 计算中心连线与矩形边缘的交点，避免箭头被目标卡片盖住。
    private static Point Edge(CanvasElement node, double dx, double dy)
    {
        double t = 0.5 / Math.Max(Math.Abs(dx) / node.Width, Math.Abs(dy) / node.Height);
        return new(node.X + node.Width / 2 + dx * t, node.Y + node.Height / 2 + dy * t);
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
        if (Math.Max(p.X, q.X) < 0 || Math.Max(p.Y, q.Y) < 0 ||
            Math.Min(p.X, q.X) > Surface.ActualWidth || Math.Min(p.Y, q.Y) > Surface.ActualHeight) return;
        _segments.Add(link.Id, (p, q));
        var selected = _selected.Contains(link.Id);
        var brush = selected ? _accent : _line;
        Links.Children.Add(new Line
        {
            X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y,
            Stroke = brush, StrokeThickness = selected ? 3 : 2
        });
        var angle = Math.Atan2(dy, dx);
        Point Wing(double offset) => new(q.X - 12 * Math.Cos(angle + offset), q.Y - 12 * Math.Sin(angle + offset));
        Links.Children.Add(new Polygon { Fill = brush, Points = new PointCollection { q, Wing(-0.45), Wing(0.45) } });
    }
}
