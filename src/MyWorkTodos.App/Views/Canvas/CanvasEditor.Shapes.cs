using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private string _activeShapeType = "rounded_rect";
    private const string _defaultShapeFillHex = "#F2EFFD";
    private readonly Dictionary<string, Border> _shapeButtons = new(StringComparer.OrdinalIgnoreCase);
    private uint? _libDragPointer;
    private string? _libDragKey;
    private string? _libDragId;
    private Point _libDragStart;
    private bool _libDragMoved;
    private Dictionary<string, CanvasElement>? _libBeforeDrag;

    private void InitShapeDrawer() => RebuildShapeLibrary();

    private void RebuildShapeLibrary()
    {
        ShapeLibraryHost.Children.Clear();
        _shapeButtons.Clear();

        var fillBrush = CachedBrush(_defaultShapeFillHex);
        var strokeBrush = PresetBorderMap.TryGetValue(_defaultShapeFillHex, out var borderHex)
            ? CachedBrush(borderHex)
            : CachedBrush("#4B5163");

        foreach (var group in CanvasShapes.All.GroupBy(s => s.Category))
        {
            var section = new StackPanel { Spacing = 6 };
            section.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"],
                Margin = new(2, 0, 0, 0)
            });

            var items = group.ToArray();
            var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            for (int c = 0; c < 4; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int rows = (items.Length + 3) / 4;
            for (int r = 0; r < rows; r++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int i = 0; i < items.Length; i++)
            {
                var def = items[i];
                double previewW = def.IsOpenStroke ? 16 : 30;
                double previewH = def.IsOpenStroke ? 24 : 22;
                var icon = new XamlPath
                {
                    Width = previewW,
                    Height = previewH,
                    Data = CanvasShapes.BuildXamlGeometry(def.Key, previewW, previewH),
                    Fill = def.IsOpenStroke ? _transparent : fillBrush,
                    Stroke = strokeBrush,
                    StrokeThickness = def.IsOpenStroke ? 1.8 : 1.3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var tile = new Border
                {
                    Height = 40,
                    CornerRadius = new(8),
                    Background = (Brush)Application.Current.Resources["SurfaceBrush"],
                    Child = icon,
                    Tag = def.Key
                };
                ToolTipService.SetToolTip(tile, $"{def.Name}（点击绘制，或直接拖到画布）");
                tile.PointerEntered += (_, _) =>
                {
                    if (!(ActiveTool == "Shape" && string.Equals(def.Key, _activeShapeType, StringComparison.OrdinalIgnoreCase)))
                        tile.Background = CachedBrush("#F3F4F8");
                };
                tile.PointerExited += (_, _) => UpdateShapeDrawerHighlight();
                tile.PointerPressed += (s, e) => OnShapeLibPress((Border)s, def.Key, e);
                tile.PointerMoved += (s, e) => OnShapeLibMove((Border)s, e);
                tile.PointerReleased += (s, e) => OnShapeLibRelease((Border)s, def.Key, e);
                tile.PointerCaptureLost += (s, e) => OnShapeLibCancel((Border)s, e);
                tile.PointerCanceled += (s, e) => OnShapeLibCancel((Border)s, e);
                Grid.SetRow(tile, i / 4);
                Grid.SetColumn(tile, i % 4);
                grid.Children.Add(tile);
                _shapeButtons[def.Key] = tile;
            }

            section.Children.Add(grid);
            ShapeLibraryHost.Children.Add(section);
        }

        UpdateShapeDrawerHighlight();
    }

    private void UpdateShapeDrawerHighlight()
    {
        bool shapeMode = ActiveTool == "Shape";
        foreach (var (key, btn) in _shapeButtons)
        {
            bool active = shapeMode && string.Equals(key, _activeShapeType, StringComparison.OrdinalIgnoreCase);
            btn.Background = (Brush)Application.Current.Resources[active ? "AccentSoftBrush" : "SurfaceBrush"];
        }
    }

    private void SelectShape(string key)
    {
        _activeShapeType = key;
        SetTool("Shape");
        UpdateShapeDrawerHighlight();
        Focus(FocusState.Programmatic);
    }

    private void ToggleShapeDrawerClick(object sender, RoutedEventArgs e)
    {
        bool opening = ShapeDrawer.Visibility != Visibility.Visible;
        ShapeDrawer.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        if (opening) TodoDrawer.Visibility = Visibility.Collapsed;
        UpdateToolAppearance();
        Focus(FocusState.Programmatic);
    }

    private void CloseShapeDrawerClick(object sender, RoutedEventArgs e)
    {
        ShapeDrawer.Visibility = Visibility.Collapsed;
        UpdateToolAppearance();
        Focus(FocusState.Programmatic);
    }

    private void OnShapeLibPress(Border tile, string key, PointerRoutedEventArgs e)
    {
        if (_editing || _pointer != null || HasActiveDrawerDrag) return;
        var pt = e.GetCurrentPoint(Surface);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (!tile.CapturePointer(e.Pointer)) return;
        _libDragPointer = e.Pointer.PointerId;
        _libDragKey = key;
        _libDragId = Ulid.NewUlid().ToString();
        _libDragStart = pt.Position;
        _libDragMoved = false;
        _libBeforeDrag = _items;
        e.Handled = true;
    }

    private void OnShapeLibMove(Border tile, PointerRoutedEventArgs e)
    {
        if (_libDragPointer != e.Pointer.PointerId || _libDragKey == null || _libDragId == null || _libBeforeDrag == null) return;
        var pos = e.GetCurrentPoint(Surface).Position;
        if (!_libDragMoved && Math.Abs(pos.X - _libDragStart.X) + Math.Abs(pos.Y - _libDragStart.Y) < 6) return;
        _libDragMoved = true;

        double drawerRight = ShapeDrawer.Visibility == Visibility.Visible ? ShapeDrawer.ActualWidth + 14 : 0;
        if (pos.X > drawerRight)
        {
            if (ReferenceEquals(_items, _libBeforeDrag)) _items = new(_libBeforeDrag);
            var def = CanvasShapes.Get(_libDragKey);
            var world = World(pos);
            var w = def.DefaultWidth;
            var h = def.DefaultHeight;
            var candidate = new CanvasElement(_libDragId, ElementKind.Rectangle,
                world.X - w / 2d, world.Y - h / 2d, w, h, "", 2,
                FillHex: _defaultShapeFillHex, ZIndex: NextZIndex(), ShapeType: _libDragKey);
            _items[_libDragId] = candidate;
            _selected.Clear();
            _selected.Add(_libDragId);
            Render();
        }
        else if (!ReferenceEquals(_items, _libBeforeDrag))
        {
            _items = _libBeforeDrag;
            _selected.Clear();
            Render();
        }
        e.Handled = true;
    }

    private void OnShapeLibRelease(Border tile, string key, PointerRoutedEventArgs e)
    {
        if (_libDragPointer != e.Pointer.PointerId) return;
        var moved = _libDragMoved;
        var id = _libDragId;
        var before = _libBeforeDrag;
        _libDragPointer = null;
        _libDragKey = null;
        _libDragId = null;
        _libBeforeDrag = null;
        _libDragMoved = false;
        tile.ReleasePointerCapture(e.Pointer);
        e.Handled = true;

        if (!moved)
        {
            SelectShape(key);
            return;
        }

        if (id != null && before != null && !ReferenceEquals(_items, before) && _items.ContainsKey(id))
        {
            var next = _items;
            _items = before;
            _selected.Clear();
            _selected.Add(id);
            Commit(next);
            SetTool("Select");
        }
        else if (before != null)
        {
            _items = before;
            Render();
        }
        Focus(FocusState.Programmatic);
    }

    private void OnShapeLibCancel(Border tile, PointerRoutedEventArgs e)
    {
        if (_libDragPointer != e.Pointer.PointerId) return;
        var before = _libBeforeDrag;
        _libDragPointer = null;
        _libDragKey = null;
        _libDragId = null;
        _libBeforeDrag = null;
        _libDragMoved = false;
        tile.ReleasePointerCapture(e.Pointer);
        if (before != null)
        {
            _items = before;
            _selected.Clear();
            Render();
        }
    }
}
