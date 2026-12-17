using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private enum Gesture { Pan, Move, Resize, Select }
    private Gesture _gesture;
    private uint? _pointer;
    private Point _start;
    private CanvasView _initial = new();
    private Dictionary<string, CanvasElement>? _beforeDrag;
    private HashSet<string> _priorSelection = [];
    private bool _moved;
    private bool _spaceHeld;
    private readonly InputSystemCursor _hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    private readonly InputSystemCursor _arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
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
        foreach (var item in _items.Values.Reverse())
            if (item.Kind != ElementKind.Arrow && item.Contains(world.X, world.Y)) return item;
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
            _ => (200, 158, 0)
        };
        var node = new CanvasElement(Ulid.NewUlid().ToString(), kind,
            at.X - width / 2d, at.Y - height / 2d, width, height, "", color);
        SetTool("Select");
        if (kind == ElementKind.Rectangle)
        {
            _selected.Clear();
            _selected.Add(node.Id);
            Commit(new(_items) { [node.Id] = node });
        }
        else _ = EditAsync(node, true);
    }

    private void Connect(CanvasElement? hit)
    {
        if (hit == null || hit.Kind == ElementKind.Arrow) { SetTool("Arrow"); return; }
        _selected.Clear();
        if (_source == null || _source == hit.Id)
        {
            _source = hit.Id;
            _selected.Add(hit.Id);
            Render();
            return;
        }
        var existing = _items.Values.FirstOrDefault(i => i.From == _source && i.To == hit.Id);
        var link = existing ?? new CanvasElement(Ulid.NewUlid().ToString(), ElementKind.Arrow,
            0, 0, 0, 0, "", 0, _source, hit.Id);
        _selected.Add(link.Id);
        if (existing == null) Commit(new(_items) { [link.Id] = link });
        SetTool("Select");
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
        else if (_tool == "Arrow") { Connect(hit); return; }
        else if (Enum.TryParse<ElementKind>(_tool, out var kind)) { AddNode(_start, kind); return; }
        else if (SingleNode is { } node && NearHandle(node, _start))
            _gesture = Gesture.Resize;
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
            }
            _gesture = Gesture.Move;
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
            if (_gesture is Gesture.Move or Gesture.Resize) _beforeDrag = _items;
        }
        Render();
    }

    private bool NearHandle(CanvasElement node, Point p)
    {
        var corner = Screen(node.X + node.Width, node.Y + node.Height);
        return Math.Abs(corner.X - p.X) < 9 && Math.Abs(corner.Y - p.Y) < 9;
    }

    private void MovePointer(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        var p = e.GetCurrentPoint(Surface).Position;
        double dx = p.X - _start.X;
        double dy = p.Y - _start.Y;
        if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 3) return;
        _moved = true;
        if (_gesture == Gesture.Pan)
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
            foreach (var id in _selected)
            {
                var item = _beforeDrag[id];
                if (item.Kind == ElementKind.Arrow) continue;
                _items[id] = _gesture == Gesture.Move
                    ? item with { X = item.X + dx, Y = item.Y + dy }
                    : item with { Width = Math.Max(80, item.Width + dx), Height = Math.Max(48, item.Height + dy) };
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
        var before = _beforeDrag;
        _beforeDrag = null;
        if (_moved && before != null && _selected.Any(id => before[id] != _items[id]))
        {
            var next = _items;
            _items = before;
            Commit(next);
        }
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
        Render();
    }

    private void DoubleClick(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_editing || _tool != "Select" || Down(VirtualKey.Space)) return;
        CancelGesture();
        var point = e.GetPosition(Surface);
        var hit = Hit(point);
        if (hit == null) AddNode(point, ElementKind.Note);
        else if (hit.Kind != ElementKind.Arrow) _ = EditAsync(hit);
        e.Handled = true;
    }
}
