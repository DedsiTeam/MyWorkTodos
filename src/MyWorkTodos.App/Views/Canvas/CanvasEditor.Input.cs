using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private enum Gesture { Pan, Move, Resize, Select, Connect, Draw }
    private enum ResizeDir { None, NW, N, NE, E, SE, S, SW, W }
    private Gesture _gesture;
    private ResizeDir _resizeDir;
    private string? _drawingId;
    private string _drawShapeKey = "rounded_rect";
    private uint? _pointer;
    private Point _start;
    private CanvasView _initial = new();
    private Dictionary<string, CanvasElement>? _beforeDrag;
    private readonly List<string> _moveChildren = [];
    private HashSet<string> _priorSelection = [];
    private bool _moved;
    private bool _spaceHeld;
    private string? _hoverNodeId;
    private string? _hoverPortNodeId;
    private int _hoverPortIndex = -1;
    private Point _connectEnd;
    private string? _connectTargetId;
    private static readonly InputSystemCursor _hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    private static readonly InputSystemCursor _arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    private static readonly InputSystemCursor _cross = InputSystemCursor.Create(InputSystemCursorShape.Cross);
    private static readonly InputSystemCursor _sizeNwSe = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast);
    private static readonly InputSystemCursor _sizeNeSw = InputSystemCursor.Create(InputSystemCursorShape.SizeNortheastSouthwest);
    private static readonly InputSystemCursor _sizeNs = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
    private static readonly InputSystemCursor _sizeWe = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    private string ActiveTool => _spaceHeld ? "Pan" : _tool;

    private void SetSpaceHeld(bool held)
    {
        if (_spaceHeld == held) return;
        _spaceHeld = held;
        UpdateToolAppearance();
    }

    private void OnEditorKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Space || !_spaceHeld) return;
        SetSpaceHeld(false);
        e.Handled = true;
    }

    private static bool Down(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private Point Center => new(Surface.ActualWidth / 2, Surface.ActualHeight / 2);
    private Point World(Point p) => new((p.X - _view.X) / _view.Zoom, (p.Y - _view.Y) / _view.Zoom);
    private Point Screen(double x, double y) => new(x * _view.Zoom + _view.X, y * _view.Zoom + _view.Y);

    private void ZoomAt(Point p, double zoom)
    {
        var world = World(p);
        zoom = Math.Clamp(zoom, 0.1, 4);
        _view = new(p.X - world.X * zoom, p.Y - world.Y * zoom, zoom);
        Render();
        Dirty();
    }

    private void Wheel(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != null || _editing) return;
        var point = e.GetCurrentPoint(Surface);
        ZoomAt(point.Position, _view.Zoom * Math.Pow(1.12, point.Properties.MouseWheelDelta / 120d));
        e.Handled = true;
    }

    private void Fit()
    {
        var nodes = _items.Values.Where(i => i.Kind != ElementKind.Arrow).ToArray();
        if (nodes.Length == 0) _view = new();
        else
        {
            var x = nodes.Min(n => n.X);
            var y = nodes.Min(n => n.Y);
            var width = nodes.Max(n => n.X + n.Width) - x;
            var height = nodes.Max(n => n.Y + n.Height) - y;
            var zoom = Math.Clamp(Math.Min((Surface.ActualWidth - 180) / width,
                (Surface.ActualHeight - 150) / height), 0.1, 2);
            _view = new(Center.X - (x + width / 2) * zoom, Center.Y - (y + height / 2) * zoom, zoom);
        }
        Render();
        Dirty();
    }

    private CanvasElement? Hit(Point p)
    {
        var world = World(p);
        var ordered = OrderedNodes();
        for (int i = ordered.Count - 1; i >= 0; i--)
            if (ordered[i].Contains(world.X, world.Y)) return ordered[i];
        foreach (var (id, line) in _segments)
        {
            var (a, b) = line;
            double x = b.X - a.X, y = b.Y - a.Y;
            var t = Math.Clamp(((p.X - a.X) * x + (p.Y - a.Y) * y) / Math.Max(1, x * x + y * y), 0, 1);
            if (Math.Pow(p.X - a.X - t * x, 2) + Math.Pow(p.Y - a.Y - t * y, 2) < 49)
                return _items[id];
        }
        return null;
    }

    private void AddNode(Point p, ElementKind kind)
    {
        var at = World(p);
        var (width, height, color) = kind switch
        {
            ElementKind.Text => (240, 76, 5),
            ElementKind.Rectangle => (220, 120, 2),
            ElementKind.Ellipse => (180, 120, 1),
            ElementKind.Diamond => (180, 124, 3),
            _ => (200, 158, 0)
        };
        var node = new CanvasElement(Ulid.NewUlid().ToString(), kind,
            at.X - width / 2d, at.Y - height / 2d, width, height, "", color, ZIndex: NextZIndex());
        SetTool("Select");
        if (IsShape(kind))
        {
            _selected.Clear();
            _selected.Add(node.Id);
            Commit(new(_items) { [node.Id] = node });
        }
        else _ = EditAsync(node, true);
    }

    private void Press(object sender, PointerRoutedEventArgs e)
    {
        if (_editing || _pointer != null) return;
        var point = e.GetCurrentPoint(Surface);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed) return;
        Focus(FocusState.Programmatic);
        _start = point.Position;
        _initial = _view;
        _moved = false;
        _priorSelection = new(_selected);
        var hit = Hit(_start);
        if (point.Properties.IsMiddleButtonPressed || Down(VirtualKey.Space) || ActiveTool == "Pan")
            _gesture = Gesture.Pan;
        else if (_tool == "Shape")
        {
            _drawShapeKey = _activeShapeType;
            _drawingId = Ulid.NewUlid().ToString();
            _gesture = Gesture.Draw;
        }
        else if (Enum.TryParse<ElementKind>(_tool, out var kind))
        {
            AddNode(_start, kind);
            return;
        }
        else if (SingleNode is { Locked: false } node && HitHandle(node, _start) is var dir && dir != ResizeDir.None)
        {
            _resizeDir = dir;
            _gesture = Gesture.Resize;
        }
        else if (HitPort(_start) is { } port)
        {
            _source = port.Node.Id;
            _connectEnd = _start;
            _connectTargetId = null;
            _gesture = Gesture.Connect;
        }
        else if (hit != null)
        {
            if (Down(VirtualKey.Control) || Down(VirtualKey.Shift))
            {
                if (!_selected.Add(hit.Id)) _selected.Remove(hit.Id);
                Render();
                return;
            }
            if (!_selected.Contains(hit.Id))
            {
                _selected.Clear();
                _selected.Add(hit.Id);
                ExpandSelectionToGroups();
            }
            if (_selected.Any(id => _items.TryGetValue(id, out var el) && el.Kind != ElementKind.Arrow && !el.Locked))
                _gesture = Gesture.Move;
            else
            {
                Render();
                return;
            }
        }
        else
        {
            if (!Down(VirtualKey.Shift) && !Down(VirtualKey.Control)) _selected.Clear();
            _priorSelection = new(_selected);
            _gesture = Gesture.Select;
        }
        if (Surface.CapturePointer(e.Pointer))
        {
            _pointer = e.Pointer.PointerId;
            if (_gesture is Gesture.Move or Gesture.Resize or Gesture.Draw) _beforeDrag = _items;
            _moveChildren.Clear();
            if (_gesture == Gesture.Move)
            {
                var movedContainers = _selected
                    .Where(id => _items.TryGetValue(id, out var el) && el.Kind == ElementKind.Container && !el.Locked)
                    .Select(id => _items[id])
                    .ToArray();
                if (movedContainers.Length > 0)
                {
                    foreach (var other in _items.Values)
                    {
                        if (other.Kind == ElementKind.Arrow || other.Locked || _selected.Contains(other.Id)) continue;
                        double cx = other.X + other.Width / 2;
                        double cy = other.Y + other.Height / 2;
                        if (movedContainers.Any(c => other.ZIndex >= c.ZIndex && c.Contains(cx, cy)))
                            _moveChildren.Add(other.Id);
                    }
                }
            }
        }
        Render();
    }

    private ResizeDir HitHandle(CanvasElement node, Point p)
    {
        var tl = Screen(node.X, node.Y);
        var br = Screen(node.X + node.Width, node.Y + node.Height);
        double cx = (tl.X + br.X) / 2;
        double cy = (tl.Y + br.Y) / 2;
        double sw = br.X - tl.X;
        double sh = br.Y - tl.Y;

        bool Near(double x, double y, double rx = 8, double ry = 8) =>
            Math.Abs(p.X - x) <= rx && Math.Abs(p.Y - y) <= ry;

        if (Near(tl.X, tl.Y)) return ResizeDir.NW;
        if (Near(br.X, tl.Y)) return ResizeDir.NE;
        if (Near(tl.X, br.Y)) return ResizeDir.SW;
        if (Near(br.X, br.Y)) return ResizeDir.SE;
        if (sw >= 42)
        {
            if (Near(cx, tl.Y, 10, 7)) return ResizeDir.N;
            if (Near(cx, br.Y, 10, 7)) return ResizeDir.S;
        }
        if (sh >= 42)
        {
            if (Near(tl.X, cy, 7, 10)) return ResizeDir.W;
            if (Near(br.X, cy, 7, 10)) return ResizeDir.E;
        }
        return ResizeDir.None;
    }

    private InputSystemCursor CursorFor(ResizeDir dir) => dir switch
    {
        ResizeDir.NW or ResizeDir.SE => _sizeNwSe,
        ResizeDir.NE or ResizeDir.SW => _sizeNeSw,
        ResizeDir.N or ResizeDir.S => _sizeNs,
        ResizeDir.W or ResizeDir.E => _sizeWe,
        _ => _arrow
    };

    private (CanvasElement Node, int Index)? HitPort(Point p)
    {
        (CanvasElement Node, int Index)? Check(CanvasElement? candidate)
        {
            if (candidate == null) return null;
            var ports = PortPoints(candidate);
            for (int i = 0; i < ports.Length; i++)
                if (Math.Abs(p.X - ports[i].X) <= 9 && Math.Abs(p.Y - ports[i].Y) <= 9)
                    return (candidate, i);
            return null;
        }

        if (Check(SingleNode) is { } singleHit) return singleHit;
        if (_hoverNodeId != null && _hoverNodeId != SingleNode?.Id &&
            _items.TryGetValue(_hoverNodeId, out var hovered))
            return Check(hovered);
        return null;
    }

    private CanvasElement? HitNodeWithMargin(Point p, double marginPx)
    {
        var world = World(p);
        var margin = marginPx / _view.Zoom;
        var ordered = OrderedNodes();
        for (int i = ordered.Count - 1; i >= 0; i--)
        {
            var n = ordered[i];
            if (world.X >= n.X - margin && world.X <= n.X + n.Width + margin &&
                world.Y >= n.Y - margin && world.Y <= n.Y + n.Height + margin)
                return n;
        }
        return null;
    }

    private void MovePointer(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer == null)
        {
            if (ActiveTool == "Select" && !_editing)
            {
                var pos = e.GetCurrentPoint(Surface).Position;
                if (SingleNode is { Locked: false } single && HitHandle(single, pos) is var dir && dir != ResizeDir.None)
                {
                    ProtectedCursor = CursorFor(dir);
                    if (_hoverPortIndex != -1) { _hoverPortIndex = -1; _hoverPortNodeId = null; Render(); }
                    return;
                }
                if (HitPort(pos) is { } port)
                {
                    ProtectedCursor = _cross;
                    if (_hoverPortNodeId != port.Node.Id || _hoverPortIndex != port.Index)
                    {
                        _hoverPortNodeId = port.Node.Id;
                        _hoverPortIndex = port.Index;
                        Render();
                    }
                    return;
                }
                ProtectedCursor = _arrow;
                var nextHover = HitNodeWithMargin(pos, 26)?.Id;
                if (nextHover != _hoverNodeId || _hoverPortIndex != -1)
                {
                    _hoverNodeId = nextHover;
                    _hoverPortNodeId = null;
                    _hoverPortIndex = -1;
                    Render();
                }
            }
            return;
        }
        if (_pointer != e.Pointer.PointerId) return;
        var p = e.GetCurrentPoint(Surface).Position;
        double dx = p.X - _start.X;
        double dy = p.Y - _start.Y;
        if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 3) return;
        _moved = true;
        if (_gesture == Gesture.Draw && _beforeDrag != null && _drawingId != null)
        {
            if (ReferenceEquals(_items, _beforeDrag)) _items = new(_beforeDrag);
            var a = World(_start);
            var b = World(p);
            double wdx = b.X - a.X;
            double wdy = b.Y - a.Y;
            if (Down(VirtualKey.Shift))
            {
                double side = Math.Max(Math.Abs(wdx), Math.Abs(wdy));
                wdx = (wdx < 0 ? -1 : 1) * side;
                wdy = (wdy < 0 ? -1 : 1) * side;
            }
            double x = Math.Min(a.X, a.X + wdx);
            double y = Math.Min(a.Y, a.Y + wdy);
            double w = Math.Max(20, Math.Abs(wdx));
            double h = Math.Max(20, Math.Abs(wdy));
            _items[_drawingId] = new CanvasElement(_drawingId, ElementKind.Rectangle, x, y, w, h, "", 2,
                FillHex: _defaultShapeFillHex, ZIndex: NextZIndex(), ShapeType: _drawShapeKey);
            _selected.Clear();
            _selected.Add(_drawingId);
        }
        else if (_gesture == Gesture.Connect)
        {
            _connectEnd = p;
            var hit = Hit(p);
            _connectTargetId = hit != null && hit.Kind != ElementKind.Arrow && hit.Id != _source ? hit.Id : null;
        }
        else if (_gesture == Gesture.Pan)
            _view = _initial with { X = _initial.X + dx, Y = _initial.Y + dy };
        else if (_gesture == Gesture.Select)
        {
            var a = World(_start);
            var b = World(p);
            _selected.Clear();
            _selected.UnionWith(_priorSelection);
            foreach (var item in _items.Values)
                if (item.Kind != ElementKind.Arrow &&
                    item.X <= Math.Max(a.X, b.X) && item.X + item.Width >= Math.Min(a.X, b.X) &&
                    item.Y <= Math.Max(a.Y, b.Y) && item.Y + item.Height >= Math.Min(a.Y, b.Y))
                    _selected.Add(item.Id);
            Place(Marquee, Math.Min(p.X, _start.X), Math.Min(p.Y, _start.Y));
            Marquee.Width = Math.Abs(dx);
            Marquee.Height = Math.Abs(dy);
            Marquee.Visibility = Visibility.Visible;
        }
        else if (_beforeDrag != null)
        {
            if (ReferenceEquals(_items, _beforeDrag)) _items = new(_beforeDrag);
            dx /= _view.Zoom;
            dy /= _view.Zoom;
            if (_gesture == Gesture.Move)
            {
                (dx, dy) = SnapMove(dx, dy);
                foreach (var id in _selected)
                {
                    var item = _beforeDrag[id];
                    if (item.Kind == ElementKind.Arrow || item.Locked) continue;
                    _items[id] = item with { X = item.X + dx, Y = item.Y + dy };
                }
                if (!Down(VirtualKey.Menu))
                {
                    foreach (var cid in _moveChildren)
                    {
                        var child = _beforeDrag[cid];
                        _items[cid] = child with { X = child.X + dx, Y = child.Y + dy };
                    }
                }
            }
            else
            {
                foreach (var id in _selected)
                {
                    var item = _beforeDrag[id];
                    if (item.Kind == ElementKind.Arrow) continue;
                    var (nx, ny, nw, nh) = SnapResize(item, _resizeDir, dx, dy);
                    _items[id] = item with { X = nx, Y = ny, Width = nw, Height = nh };
                }
            }
        }
        Render();
    }

    private void Release(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        Surface.ReleasePointerCapture(e.Pointer);
        Marquee.Visibility = Visibility.Collapsed;
        ClearGuides();
        var before = _beforeDrag;
        _beforeDrag = null;
        if (_gesture == Gesture.Draw)
        {
            var id = _drawingId;
            _drawingId = null;
            if (id != null && before != null)
            {
                if (!_moved)
                {
                    var at = World(_start);
                    var def = CanvasShapes.Get(_drawShapeKey);
                    bool square = Down(VirtualKey.Shift);
                    double w = square ? Math.Max(def.DefaultWidth, def.DefaultHeight) : def.DefaultWidth;
                    double h = square ? w : def.DefaultHeight;
                    var next = new Dictionary<string, CanvasElement>(before)
                    {
                        [id] = new CanvasElement(id, ElementKind.Rectangle, at.X - w / 2d, at.Y - h / 2d, w, h, "", 2,
                            FillHex: _defaultShapeFillHex, ZIndex: NextZIndex(), ShapeType: _drawShapeKey)
                    };
                    _items = before;
                    _selected.Clear();
                    _selected.Add(id);
                    Commit(next);
                }
                else if (_items.TryGetValue(id, out var drawn))
                {
                    var next = _items;
                    if (drawn.Width < 40 || drawn.Height < 40)
                    {
                        double side = Math.Max(40, Math.Max(drawn.Width, drawn.Height));
                        next[id] = Down(VirtualKey.Shift)
                            ? drawn with { Width = side, Height = side }
                            : drawn with { Width = Math.Max(40, drawn.Width), Height = Math.Max(40, drawn.Height) };
                    }
                    _items = before;
                    _selected.Clear();
                    _selected.Add(id);
                    Commit(next);
                }
            }
            SetTool("Select");
            return;
        }
        if (_gesture == Gesture.Connect)
        {
            var from = _source;
            var to = _connectTargetId;
            _source = null;
            _connectTargetId = null;
            if (from != null && to != null && from != to && _items.ContainsKey(from) && _items.ContainsKey(to))
            {
                var existing = _items.Values.FirstOrDefault(i => i.Kind == ElementKind.Arrow && i.From == from && i.To == to);
                var link = existing ?? new CanvasElement(Ulid.NewUlid().ToString(), ElementKind.Arrow,
                    0, 0, 0, 0, "", 0, from, to);
                _selected.Clear();
                _selected.Add(link.Id);
                if (existing == null) Commit(new(_items) { [link.Id] = link });
            }
            Render();
            return;
        }
        if (_moved && before != null &&
            (_selected.Any(id => before[id] != _items[id]) || _moveChildren.Any(id => before[id] != _items[id])))
        {
            var next = _items;
            _items = before;
            Commit(next);
        }
        _moveChildren.Clear();
        if (_moved && _gesture == Gesture.Pan) Dirty();
        Render();
    }

    private void Lost(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer == e.Pointer.PointerId) CancelGesture();
    }

    private void CancelGesture()
    {
        if (_pointer == null) return;
        _pointer = null;
        Surface.ReleasePointerCaptures();
        _view = _initial;
        _items = _beforeDrag ?? _items;
        _beforeDrag = null;
        _selected.Clear();
        _selected.UnionWith(_priorSelection);
        Marquee.Visibility = Visibility.Collapsed;
        _source = null;
        _connectTargetId = null;
        _drawingId = null;
        _moveChildren.Clear();
        ClearGuides();
        Render();
    }

    private void DoubleClick(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_editing || _tool != "Select" || Down(VirtualKey.Space)) return;
        CancelGesture();
        var point = e.GetPosition(Surface);
        var hit = Hit(point);
        if (hit == null) AddNode(point, ElementKind.Note);
        else if (hit.Kind != ElementKind.Image && !hit.Locked) _ = EditAsync(hit);
        e.Handled = true;
    }

    private void RightClick(object sender, RightTappedRoutedEventArgs e)
    {
        if (_editing || _pointer != null) return;
        e.Handled = true;
        Focus(FocusState.Programmatic);
        var point = e.GetPosition(Surface);
        var hit = Hit(point);
        var menu = new MenuFlyout();

        MenuFlyoutItem Item(string text, Action action, string? glyph = null, string? shortcut = null)
        {
            var m = new MenuFlyoutItem { Text = shortcut is null ? text : $"{text}   ({shortcut})" };
            if (glyph != null) m.Icon = new FontIcon { Glyph = glyph };
            m.Click += (_, _) => { action(); Focus(FocusState.Programmatic); };
            return m;
        }

        if (hit != null)
        {
            if (!_selected.Contains(hit.Id))
            {
                _selected.Clear();
                _selected.Add(hit.Id);
                ExpandSelectionToGroups();
                Render();
            }

            if (SingleEditable is { } single)
                menu.Items.Add(Item(single.Kind switch
                {
                    ElementKind.Arrow => "编辑连线标签",
                    ElementKind.Ddd => "编辑字段 / 方法",
                    _ => "编辑文字"
                }, () => _ = EditAsync(single), "\uE70F", "F2"));

            var selNodes = SelectedNodes();
            bool hasNodes = selNodes.Length > 0;
            bool allLocked = hasNodes && selNodes.All(n => n.Locked);
            if (hasNodes)
            {
                if (!allLocked)
                {
                    menu.Items.Add(Item("创建副本", Duplicate, "\uE8C8", "Ctrl+D"));
                    menu.Items.Add(Item("复制", Copy, "\uE8C8", "Ctrl+C"));
                    if (SingleNode != null)
                        menu.Items.Add(Item("复制样式", CopyStyle, "\uEF3C", "Ctrl+Shift+C"));
                    if (_copiedStyle != null)
                        menu.Items.Add(Item("粘贴样式", PasteStyle, "\uE771", "Ctrl+Shift+V"));
                }
            }
            if (_clipboard.Count > 0)
                menu.Items.Add(Item("粘贴", () => Paste(), "\uE77F", "Ctrl+V"));

            if (hasNodes)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                if (!IsSingleGroup(selNodes) && selNodes.Count(n => !n.Locked) >= 2)
                    menu.Items.Add(Item("编组", GroupSelected, "\uF168", "Ctrl+G"));
                if (selNodes.Any(n => !n.Locked && !string.IsNullOrEmpty(n.GroupId)))
                    menu.Items.Add(Item("取消编组", UngroupSelected, "\uF169", "Ctrl+Shift+G"));
                menu.Items.Add(Item(allLocked ? "解锁" : "锁定", ToggleLockSelected,
                    allLocked ? "\uE785" : "\uE72E", "Ctrl+L"));

                if (!allLocked)
                {
                    var layerMenu = new MenuFlyoutSubItem { Text = "图层顺序", Icon = new FontIcon { Glyph = "\uE81E" } };
                    layerMenu.Items.Add(Item("置于顶层", () => ReorderLayer("Front"), shortcut: "Ctrl+Shift+]"));
                    layerMenu.Items.Add(Item("上移一层", () => ReorderLayer("Forward"), shortcut: "Ctrl+]"));
                    layerMenu.Items.Add(Item("下移一层", () => ReorderLayer("Backward"), shortcut: "Ctrl+["));
                    layerMenu.Items.Add(Item("置于底层", () => ReorderLayer("Back"), shortcut: "Ctrl+Shift+["));
                    menu.Items.Add(layerMenu);
                }
            }

            if (_selected.Any(id => _items.TryGetValue(id, out var el) && !el.Locked))
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                menu.Items.Add(Item("删除", DeleteSelected, "\uE74D", "Delete"));
            }
        }
        else
        {
            var selNodes = SelectedNodes();
            if (selNodes.Length > 0)
            {
                bool allLocked = selNodes.All(n => n.Locked);
                if (!IsSingleGroup(selNodes) && selNodes.Count(n => !n.Locked) >= 2)
                    menu.Items.Add(Item("编组", GroupSelected, "\uF168", "Ctrl+G"));
                if (selNodes.Any(n => !n.Locked && !string.IsNullOrEmpty(n.GroupId)))
                    menu.Items.Add(Item("取消编组", UngroupSelected, "\uF169", "Ctrl+Shift+G"));
                menu.Items.Add(Item(allLocked ? "解锁选中项" : "锁定选中项", ToggleLockSelected,
                    allLocked ? "\uE785" : "\uE72E", "Ctrl+L"));
                menu.Items.Add(new MenuFlyoutSeparator());
            }

            var addMenu = new MenuFlyoutSubItem { Text = "在此处添加", Icon = new FontIcon { Glyph = "\uE710" } };
            addMenu.Items.Add(Item("便签", () => AddNode(point, ElementKind.Note), "\uE70B"));
            addMenu.Items.Add(Item("文字", () => AddNode(point, ElementKind.Text), "\uE8D2"));
            addMenu.Items.Add(Item("矩形", () => AddNode(point, ElementKind.Rectangle), "\uE739"));
            addMenu.Items.Add(Item("椭圆", () => AddNode(point, ElementKind.Ellipse)));
            addMenu.Items.Add(Item("菱形", () => AddNode(point, ElementKind.Diamond)));
            addMenu.Items.Add(new MenuFlyoutSeparator());
            var atWorldForAdd = World(point);
            addMenu.Items.Add(Item("插入本地图片...", () => _ = InsertLocalImageAsync(atWorldForAdd), "\uE91B"));
            menu.Items.Add(addMenu);

            var atWorld = World(point);
            menu.Items.Add(Item("粘贴到此处", () => PasteCommandAsync(atWorld), "\uE77F", "Ctrl+V"));

            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item("全选", () => Command("All"), "\uE8B3", "Ctrl+A"));
            menu.Items.Add(Item("显示全部", Fit, "\uE740", "F"));
        }

        menu.ShowAt(Surface, new FlyoutShowOptions { Position = point });
    }
}
