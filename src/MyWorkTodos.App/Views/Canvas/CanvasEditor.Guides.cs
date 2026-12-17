using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private readonly record struct GuideLine(bool Vertical, double Coord, double Start, double End);

    private readonly List<GuideLine> _guides = [];
    private readonly SolidColorBrush _guideBrush = BrushOf(0xE03E8C);

    private double SnapThreshold => 6 / _view.Zoom;

    private void ClearGuides() => _guides.Clear();

    private (double Dx, double Dy) SnapMove(double dx, double dy)
    {
        _guides.Clear();
        if (_beforeDrag == null || Down(VirtualKey.Menu)) return (dx, dy);

        var moving = _selected
            .Where(id => _beforeDrag.TryGetValue(id, out var el) && el.Kind != ElementKind.Arrow)
            .Select(id => _beforeDrag[id])
            .ToArray();
        if (moving.Length == 0) return (dx, dy);

        var targets = _beforeDrag.Values
            .Where(i => i.Kind != ElementKind.Arrow && !_selected.Contains(i.Id) && !_moveChildren.Contains(i.Id))
            .ToArray();
        if (targets.Length == 0) return (dx, dy);

        double left = moving.Min(i => i.X) + dx;
        double right = moving.Max(i => i.X + i.Width) + dx;
        double centerX = (left + right) / 2;
        double top = moving.Min(i => i.Y) + dy;
        double bottom = moving.Max(i => i.Y + i.Height) + dy;
        double centerY = (top + bottom) / 2;

        var threshold = SnapThreshold;
        double? bestDx = null;
        double bestAbsX = threshold;

        ReadOnlySpan<double> moveX = [left, centerX, right];
        foreach (var t in targets)
        {
            ReadOnlySpan<double> targetX = [t.X, t.X + t.Width / 2, t.X + t.Width];
            foreach (var mx in moveX)
            {
                foreach (var tx in targetX)
                {
                    var diff = tx - mx;
                    var abs = Math.Abs(diff);
                    if (abs < bestAbsX)
                    {
                        bestAbsX = abs;
                        bestDx = diff;
                    }
                }
            }
        }

        double? bestDy = null;
        double bestAbsY = threshold;
        ReadOnlySpan<double> moveY = [top, centerY, bottom];
        foreach (var t in targets)
        {
            ReadOnlySpan<double> targetY = [t.Y, t.Y + t.Height / 2, t.Y + t.Height];
            foreach (var my in moveY)
            {
                foreach (var ty in targetY)
                {
                    var diff = ty - my;
                    var abs = Math.Abs(diff);
                    if (abs < bestAbsY)
                    {
                        bestAbsY = abs;
                        bestDy = diff;
                    }
                }
            }
        }

        if (bestDx is double sdx)
        {
            dx += sdx;
            left += sdx;
            centerX += sdx;
            right += sdx;
        }
        if (bestDy is double sdy)
        {
            dy += sdy;
            top += sdy;
            centerY += sdy;
            bottom += sdy;
        }

        var eps = 0.5 / _view.Zoom;
        if (bestDx.HasValue)
            CollectVerticalGuides([left, centerX, right], top, bottom, targets, eps);
        if (bestDy.HasValue)
            CollectHorizontalGuides([top, centerY, bottom], left, right, targets, eps);

        return (dx, dy);
    }

    private (double X, double Y, double Width, double Height) SnapResize(
        CanvasElement item, ResizeDir dir, double dx, double dy)
    {
        _guides.Clear();
        const double minW = 80, minH = 48;

        bool moveLeft = dir is ResizeDir.NW or ResizeDir.W or ResizeDir.SW;
        bool moveRight = dir is ResizeDir.NE or ResizeDir.E or ResizeDir.SE;
        bool moveTop = dir is ResizeDir.NW or ResizeDir.N or ResizeDir.NE;
        bool moveBottom = dir is ResizeDir.SW or ResizeDir.S or ResizeDir.SE;
        bool cornerShift = Down(VirtualKey.Shift) && (moveLeft || moveRight) && (moveTop || moveBottom);

        double left = moveLeft ? Math.Min(item.X + item.Width - minW, item.X + dx) : item.X;
        double right = moveRight ? Math.Max(item.X + minW, item.X + item.Width + dx) : item.X + item.Width;
        double top = moveTop ? Math.Min(item.Y + item.Height - minH, item.Y + dy) : item.Y;
        double bottom = moveBottom ? Math.Max(item.Y + minH, item.Y + item.Height + dy) : item.Y + item.Height;

        if (cornerShift)
        {
            if (item.Kind == ElementKind.Image && item.Height > 0)
            {
                double ratio = item.Width / item.Height;
                double w = Math.Max(minW, right - left);
                double h = Math.Max(minH, w / ratio);
                w = h * ratio;
                if (moveLeft) left = right - w; else right = left + w;
                if (moveTop) top = bottom - h; else bottom = top + h;
            }
            else
            {
                double side = Math.Max(minW, Math.Max(right - left, bottom - top));
                if (moveLeft) left = right - side; else right = left + side;
                if (moveTop) top = bottom - side; else bottom = top + side;
            }
        }

        if (cornerShift || _beforeDrag == null || Down(VirtualKey.Menu))
            return (left, top, right - left, bottom - top);

        var targets = _beforeDrag.Values
            .Where(i => i.Kind != ElementKind.Arrow && i.Id != item.Id)
            .ToArray();
        if (targets.Length == 0)
            return (left, top, right - left, bottom - top);

        var threshold = SnapThreshold;
        double? snappedX = null;
        if (moveLeft || moveRight)
        {
            double edge = moveLeft ? left : right;
            double bestAbs = threshold;
            foreach (var t in targets)
            {
                ReadOnlySpan<double> targetX = [t.X, t.X + t.Width / 2, t.X + t.Width];
                foreach (var tx in targetX)
                {
                    if (moveLeft && right - tx < minW) continue;
                    if (moveRight && tx - left < minW) continue;
                    var abs = Math.Abs(tx - edge);
                    if (abs < bestAbs)
                    {
                        bestAbs = abs;
                        snappedX = tx;
                    }
                }
            }
            if (snappedX is double sx)
            {
                if (moveLeft) left = sx;
                else right = sx;
            }
        }

        double? snappedY = null;
        if (moveTop || moveBottom)
        {
            double edge = moveTop ? top : bottom;
            double bestAbs = threshold;
            foreach (var t in targets)
            {
                ReadOnlySpan<double> targetY = [t.Y, t.Y + t.Height / 2, t.Y + t.Height];
                foreach (var ty in targetY)
                {
                    if (moveTop && bottom - ty < minH) continue;
                    if (moveBottom && ty - top < minH) continue;
                    var abs = Math.Abs(ty - edge);
                    if (abs < bestAbs)
                    {
                        bestAbs = abs;
                        snappedY = ty;
                    }
                }
            }
            if (snappedY is double sy)
            {
                if (moveTop) top = sy;
                else bottom = sy;
            }
        }

        var eps = 0.5 / _view.Zoom;
        if (snappedX is double gx)
            CollectVerticalGuides([gx], top, bottom, targets, eps);
        if (snappedY is double gy)
            CollectHorizontalGuides([gy], left, right, targets, eps);

        return (left, top, right - left, bottom - top);
    }

    private void CollectVerticalGuides(double[] anchors, double minY, double maxY, CanvasElement[] targets, double eps)
    {
        foreach (var x in anchors)
        {
            double start = minY, end = maxY;
            bool matched = false;
            foreach (var t in targets)
            {
                if (Math.Abs(t.X - x) <= eps ||
                    Math.Abs(t.X + t.Width / 2 - x) <= eps ||
                    Math.Abs(t.X + t.Width - x) <= eps)
                {
                    matched = true;
                    start = Math.Min(start, t.Y);
                    end = Math.Max(end, t.Y + t.Height);
                }
            }
            if (matched && !_guides.Any(g => g.Vertical && Math.Abs(g.Coord - x) <= eps))
                _guides.Add(new(true, x, start, end));
        }
    }

    private void CollectHorizontalGuides(double[] anchors, double minX, double maxX, CanvasElement[] targets, double eps)
    {
        foreach (var y in anchors)
        {
            double start = minX, end = maxX;
            bool matched = false;
            foreach (var t in targets)
            {
                if (Math.Abs(t.Y - y) <= eps ||
                    Math.Abs(t.Y + t.Height / 2 - y) <= eps ||
                    Math.Abs(t.Y + t.Height - y) <= eps)
                {
                    matched = true;
                    start = Math.Min(start, t.X);
                    end = Math.Max(end, t.X + t.Width);
                }
            }
            if (matched && !_guides.Any(g => !g.Vertical && Math.Abs(g.Coord - y) <= eps))
                _guides.Add(new(false, y, start, end));
        }
    }

    private void RenderGuides()
    {
        Guides.Children.Clear();
        if (_guides.Count == 0) return;
        const double pad = 12;
        foreach (var g in _guides)
        {
            var a = g.Vertical ? Screen(g.Coord, g.Start) : Screen(g.Start, g.Coord);
            var b = g.Vertical ? Screen(g.Coord, g.End) : Screen(g.End, g.Coord);
            Guides.Children.Add(new Line
            {
                X1 = g.Vertical ? a.X : a.X - pad,
                Y1 = g.Vertical ? a.Y - pad : a.Y,
                X2 = g.Vertical ? b.X : b.X + pad,
                Y2 = g.Vertical ? b.Y + pad : b.Y,
                Stroke = _guideBrush,
                StrokeThickness = 1.2,
                StrokeDashArray = [4, 3]
            });
        }
    }
}
