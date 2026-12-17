using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private void ArrangeClick(object sender, RoutedEventArgs e)
    {
        if (_editing || _pointer != null || sender is not Button { Tag: string action }) return;
        var nodes = _items.Values.Where(i => i.Kind != ElementKind.Arrow && !i.Locked && _selected.Contains(i.Id)).ToArray();
        if (nodes.Length < 2) return;

        var next = new Dictionary<string, CanvasElement>(_items);
        if (action is "GapX" or "GapY" or "EvenX" or "EvenY")
        {
            double? gap = null;
            if (action is "GapX" or "GapY")
            {
                if (!double.IsFinite(GapInput.Value) || GapInput.Value < 0)
                {
                    GapInput.Focus(FocusState.Programmatic);
                    return;
                }
                gap = GapInput.Value;
            }
            else if (nodes.Length < 3) return;

            Distribute(nodes, next, action is "GapX" or "EvenX", gap);
            SpacingFlyout.Hide();
        }
        else
        {
            var left = nodes.Min(i => i.X);
            var right = nodes.Max(i => i.X + i.Width);
            var top = nodes.Min(i => i.Y);
            var bottom = nodes.Max(i => i.Y + i.Height);
            foreach (var item in nodes)
            {
                next[item.Id] = action switch
                {
                    "Left" => item with { X = left },
                    "CenterX" => item with { X = (left + right - item.Width) / 2 },
                    "Right" => item with { X = right - item.Width },
                    "Top" => item with { Y = top },
                    "CenterY" => item with { Y = (top + bottom - item.Height) / 2 },
                    "Bottom" => item with { Y = bottom - item.Height },
                    _ => item
                };
            }
        }

        if (nodes.Any(i => next[i.Id] != i)) Commit(next);
        Focus(FocusState.Programmatic);
    }

    private static void Distribute(CanvasElement[] nodes, Dictionary<string, CanvasElement> next,
        bool horizontal, double? requestedGap)
    {
        double Start(CanvasElement i) => horizontal ? i.X : i.Y;
        double Size(CanvasElement i) => horizontal ? i.Width : i.Height;

        var ordered = nodes.OrderBy(Start).ThenBy(i => horizontal ? i.Y : i.X).ToArray();
        var position = Start(ordered[0]);
        // 固定最左或最上端。原范围不足以容纳所有元素时向右或向下展开，不制造负间距。
        var span = ordered.Max(i => Start(i) + Size(i)) - position;
        var gap = requestedGap ?? Math.Max(0, (span - ordered.Sum(Size)) / (ordered.Length - 1));
        foreach (var item in ordered)
        {
            next[item.Id] = horizontal ? item with { X = position } : item with { Y = position };
            position += Size(item) + gap;
        }
    }

    private Dictionary<string, CanvasElement>? _orderedNodesSource;
    private int _orderedNodesCount = -1;
    private List<CanvasElement> _orderedNodesCache = [];

    private List<CanvasElement> OrderedNodes()
    {
        if (ReferenceEquals(_orderedNodesSource, _items) && _orderedNodesCount == _items.Count)
        {
            if (_pointer != null || HasActiveDrawerDrag)
            {
                for (int i = 0; i < _orderedNodesCache.Count; i++)
                    _orderedNodesCache[i] = _items[_orderedNodesCache[i].Id];
            }
            return _orderedNodesCache;
        }
        _orderedNodesSource = _items;
        _orderedNodesCount = _items.Count;
        _orderedNodesCache = _items.Values
            .Where(i => i.Kind != ElementKind.Arrow)
            .OrderBy(i => i.ZIndex)
            .ThenBy(i => i.Id, StringComparer.Ordinal)
            .ToList();
        return _orderedNodesCache;
    }

    private int NextZIndex() =>
        _items.Values.Where(i => i.Kind != ElementKind.Arrow).Select(i => i.ZIndex).DefaultIfEmpty(0).Max() + 1;

    private void LayerClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        LayerFlyout.Hide();
        ReorderLayer(action);
    }

    private void ReorderLayer(string action)
    {
        if (_editing || _pointer != null) return;
        var ordered = OrderedNodes();
        if (ordered.Count < 2 || !ordered.Any(n => _selected.Contains(n.Id))) return;

        switch (action)
        {
            case "Front":
            {
                var stay = ordered.Where(n => !_selected.Contains(n.Id)).ToList();
                var move = ordered.Where(n => _selected.Contains(n.Id)).ToList();
                ordered = [.. stay, .. move];
                break;
            }
            case "Back":
            {
                var move = ordered.Where(n => _selected.Contains(n.Id)).ToList();
                var stay = ordered.Where(n => !_selected.Contains(n.Id)).ToList();
                ordered = [.. move, .. stay];
                break;
            }
            case "Forward":
                for (int i = ordered.Count - 2; i >= 0; i--)
                    if (_selected.Contains(ordered[i].Id) && !_selected.Contains(ordered[i + 1].Id))
                        (ordered[i], ordered[i + 1]) = (ordered[i + 1], ordered[i]);
                break;
            case "Backward":
                for (int i = 1; i < ordered.Count; i++)
                    if (_selected.Contains(ordered[i].Id) && !_selected.Contains(ordered[i - 1].Id))
                        (ordered[i], ordered[i - 1]) = (ordered[i - 1], ordered[i]);
                break;
            default:
                return;
        }

        var next = new Dictionary<string, CanvasElement>(_items);
        bool changed = false;
        for (int i = 0; i < ordered.Count; i++)
        {
            var item = ordered[i];
            int z = i + 1;
            if (item.ZIndex != z)
            {
                next[item.Id] = item with { ZIndex = z };
                changed = true;
            }
        }
        if (changed) Commit(next);
        Focus(FocusState.Programmatic);
    }

    private void GroupSelected()
    {
        if (_editing || _pointer != null) return;
        var nodes = SelectedNodes().Where(n => !n.Locked).ToArray();
        if (nodes.Length < 2) return;
        var groupId = Ulid.NewUlid().ToString();
        var next = new Dictionary<string, CanvasElement>(_items);
        foreach (var n in nodes) next[n.Id] = n with { GroupId = groupId };
        Commit(next);
        _ = FlashStatusAsync("已编组");
    }

    private void UngroupSelected()
    {
        if (_editing || _pointer != null) return;
        var nodes = SelectedNodes().Where(n => !n.Locked && !string.IsNullOrEmpty(n.GroupId)).ToArray();
        if (nodes.Length == 0) return;
        var next = new Dictionary<string, CanvasElement>(_items);
        foreach (var n in nodes) next[n.Id] = n with { GroupId = null };
        Commit(next);
        _ = FlashStatusAsync("已取消编组");
    }

    private void SetLockedSelected(bool locked)
    {
        if (_editing || _pointer != null) return;
        var nodes = SelectedNodes();
        if (nodes.Length == 0) return;
        var next = new Dictionary<string, CanvasElement>(_items);
        bool changed = false;
        foreach (var n in nodes)
        {
            if (n.Locked == locked) continue;
            next[n.Id] = n with { Locked = locked };
            changed = true;
        }
        if (changed)
        {
            Commit(next);
            _ = FlashStatusAsync(locked ? "已锁定" : "已解锁");
        }
    }

    private void ToggleLockSelected()
    {
        var nodes = SelectedNodes();
        if (nodes.Length == 0) return;
        SetLockedSelected(!nodes.All(n => n.Locked));
    }

    private static bool IsSingleGroup(CanvasElement[] nodes) =>
        nodes.Length >= 2 &&
        !string.IsNullOrEmpty(nodes[0].GroupId) &&
        nodes.All(n => n.GroupId == nodes[0].GroupId);

    private void ExpandSelectionToGroups()
    {
        var groupIds = _selected
            .Where(id => _items.TryGetValue(id, out var el) && !string.IsNullOrEmpty(el.GroupId))
            .Select(id => _items[id].GroupId!)
            .ToHashSet();
        if (groupIds.Count == 0) return;
        foreach (var item in _items.Values)
            if (item.GroupId != null && groupIds.Contains(item.GroupId))
                _selected.Add(item.Id);
    }

    private void LockButtonClick(object sender, RoutedEventArgs e)
    {
        ToggleLockSelected();
        Focus(FocusState.Programmatic);
    }
}
