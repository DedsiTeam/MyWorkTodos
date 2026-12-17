using System.Drawing.Drawing2D;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace MyWorkTodos;

/// <summary>WinUI 3 矢量图形适配层：纯几何与 GDI/SVG 导出委托给 MyWorkTodos.Canvas.CanvasShapeGeometry。</summary>
internal static class CanvasShapes
{
    public static ShapeDef[] All => CanvasShapeGeometry.All;

    public static ShapeDef Resolve(CanvasElement item) => CanvasShapeGeometry.Resolve(item);

    public static ShapeDef Get(string key) => CanvasShapeGeometry.Get(key);

    public static Thickness TextPadding(string key, double w, double h)
    {
        var (l, t, r, b) = CanvasShapeGeometry.TextPaddingInsets(key, w, h);
        return new Thickness(l, t, r, b);
    }

    public static Geometry BuildXamlGeometry(string key, double w, double h)
    {
        var sink = new XamlSink();
        CanvasShapeGeometry.Emit(sink, key, Math.Max(4, w), Math.Max(4, h));
        return sink.Build();
    }

    public static GraphicsPath BuildGdiPath(string key, double x, double y, double w, double h) =>
        CanvasShapeGeometry.BuildGdiPath(key, x, y, w, h);

    public static string BuildSvgPath(string key, double x, double y, double w, double h) =>
        CanvasShapeGeometry.BuildSvgPath(key, x, y, w, h);

    private sealed class XamlSink : IShapePathSink
    {
        private readonly GeometryGroup _group = new();
        private PathGeometry? _path;
        private PathFigure? _fig;

        public Geometry Build() => _group;

        private PathGeometry EnsurePath()
        {
            if (_path == null)
            {
                _path = new PathGeometry();
                _group.Children.Add(_path);
            }
            return _path;
        }

        public void Begin(double x, double y, bool closed = true)
        {
            _fig = new PathFigure { StartPoint = new Point(x, y), IsClosed = closed, IsFilled = closed };
            EnsurePath().Figures.Add(_fig);
        }

        public void Line(double x, double y) =>
            _fig?.Segments.Add(new LineSegment { Point = new Point(x, y) });

        public void Cubic(double x1, double y1, double x2, double y2, double x3, double y3) =>
            _fig?.Segments.Add(new BezierSegment
            {
                Point1 = new Point(x1, y1),
                Point2 = new Point(x2, y2),
                Point3 = new Point(x3, y3)
            });

        public void End() => _fig = null;

        public void AddEllipse(double x, double y, double w, double h) =>
            _group.Children.Add(new EllipseGeometry
            {
                Center = new Point(x + w / 2, y + h / 2),
                RadiusX = w / 2,
                RadiusY = h / 2
            });

        public void AddRoundedRect(double x, double y, double w, double h, double r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2);
            double k = r * 0.5522847498;
            Begin(x + r, y);
            Line(x + w - r, y);
            Cubic(x + w - r + k, y, x + w, y + r - k, x + w, y + r);
            Line(x + w, y + h - r);
            Cubic(x + w, y + h - r + k, x + w - r + k, y + h, x + w - r, y + h);
            Line(x + r, y + h);
            Cubic(x + r - k, y + h, x, y + h - r + k, x, y + h - r);
            Line(x, y + r);
            Cubic(x, y + r - k, x + r - k, y, x + r, y);
            End();
        }
    }
}
