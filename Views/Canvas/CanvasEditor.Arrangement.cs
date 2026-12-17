using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private void ArrangeClick(object sender, RoutedEventArgs e)
    {
        if (_editing || _pointer != null || sender is not Button { Tag: string action }) return;
        var nodes = _items.Values.Where(i => i.Kind != ElementKind.Arrow && _selected.Contains(i.Id)).ToArray();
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
}
