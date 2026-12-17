using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using GdiRectF = System.Drawing.RectangleF;

namespace MyWorkTodos;

public sealed record ShapeDef(
    string Key,
    string Name,
    string Category,
    string Keywords,
    double DefaultWidth = 180,
    double DefaultHeight = 110,
    bool IsOpenStroke = false);

public interface IShapePathSink
{
    void Begin(double x, double y, bool closed = true);
    void Line(double x, double y);
    void Cubic(double x1, double y1, double x2, double y2, double x3, double y3);
    void End();
    void AddEllipse(double x, double y, double w, double h);
    void AddRoundedRect(double x, double y, double w, double h, double r);
}

public static class CanvasShapeGeometry
{
    public static readonly ShapeDef[] All =
    [
        // 流程图 (10)
        new("rect", "矩形 / 流程", "流程图", "矩形 流程 方框 rect process", 200, 110),
        new("rounded_rect", "圆角矩形", "流程图", "圆角 矩形 流程 rounded", 200, 110),
        new("pill", "起止 / 胶囊", "流程图", "开始 结束 起止 胶囊 pill terminator", 190, 84),
        new("diamond", "判断 / 菱形", "流程图", "菱形 判断 条件 分支 diamond decision", 180, 124),
        new("parallelogram", "输入输出", "流程图", "平行四边形 输入 输出 数据 io parallelogram", 200, 106),
        new("document", "文档", "流程图", "文档 报告 波浪 document", 190, 116),
        new("cylinder", "数据库", "流程图", "数据库 圆柱 存储 cylinder db database", 140, 148),
        new("subprocess", "子流程", "流程图", "子流程 模块 subprocess", 200, 110),
        new("hexagon", "准备 / 六边形", "流程图", "六边形 准备 hexagon preparation", 190, 110),
        new("cloud", "云朵", "流程图", "云朵 云端 服务 cloud", 210, 130),

        // 基础图形 (8)
        new("ellipse", "圆形 / 椭圆", "基础图形", "圆 椭圆 正圆 ellipse circle", 160, 120),
        new("triangle", "三角形", "基础图形", "三角形 正三角 triangle", 150, 130),
        new("triangle_down", "倒三角形", "基础图形", "倒三角 漏斗 triangle", 150, 130),
        new("pentagon", "五边形", "基础图形", "五边形 多边形 pentagon", 146, 140),
        new("trapezoid", "梯形", "基础图形", "梯形 trapezoid", 190, 110),
        new("octagon", "八边形", "基础图形", "八边形 多边形 octagon", 146, 146),
        new("star", "五角星", "基础图形", "五角星 星星 收藏 star", 150, 144),
        new("cross", "十字形", "基础图形", "十字 加号 cross plus", 140, 140),

        // 方向与标注 (6)
        new("arrow_right", "右箭头", "方向与标注", "右箭头 方向 arrow right", 190, 86),
        new("arrow_left", "左箭头", "方向与标注", "左箭头 方向 arrow left", 190, 86),
        new("arrow_double", "双向箭头", "方向与标注", "双向箭头 交互 arrow double", 200, 86),
        new("callout", "对话气泡", "方向与标注", "气泡 注释 标注 评论 callout", 200, 126),
        new("brace_left", "左大括号", "方向与标注", "左大括号 括号 注释 分组 brace", 48, 150, IsOpenStroke: true),
        new("brace_right", "右大括号", "方向与标注", "右大括号 括号 注释 分组 brace", 48, 150, IsOpenStroke: true),
    ];

    private static readonly Dictionary<string, ShapeDef> Map =
        All.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

    public static ShapeDef Resolve(CanvasElement item)
    {
        if (!string.IsNullOrWhiteSpace(item.ShapeType) && Map.TryGetValue(item.ShapeType, out var def))
            return def;
        return item.Kind switch
        {
            ElementKind.Ellipse => Map["ellipse"],
            ElementKind.Diamond => Map["diamond"],
            _ => Map["rounded_rect"]
        };
    }

    public static ShapeDef Get(string key) =>
        Map.TryGetValue(key, out var def) ? def : Map["rounded_rect"];

    public static (double Left, double Top, double Right, double Bottom) TextPaddingInsets(string key, double w, double h) => key switch
    {
        "diamond" => (w * 0.16, h * 0.14, w * 0.16, h * 0.14),
        "ellipse" => (w * 0.12, h * 0.10, w * 0.12, h * 0.10),
        "triangle" => (w * 0.18, h * 0.34, w * 0.18, h * 0.08),
        "triangle_down" => (w * 0.18, h * 0.08, w * 0.18, h * 0.34),
        "cylinder" => (w * 0.08, h * 0.24, w * 0.08, h * 0.12),
        "document" => (12, 10, 12, h * 0.18),
        "subprocess" => (w * 0.15, 10, w * 0.15, 10),
        "parallelogram" => (w * 0.18, 10, w * 0.18, 10),
        "hexagon" => (w * 0.18, 10, w * 0.18, 10),
        "trapezoid" => (w * 0.16, 10, w * 0.16, 10),
        "callout" => (12, 10, 12, h * 0.24),
        "star" => (w * 0.24, h * 0.26, w * 0.24, h * 0.22),
        "cloud" => (w * 0.14, h * 0.20, w * 0.14, h * 0.16),
        "arrow_right" => (10, 8, w * 0.28, 8),
        "arrow_left" => (w * 0.28, 8, 10, 8),
        "arrow_double" => (w * 0.22, 8, w * 0.22, 8),
        _ => (12, 12, 12, 12)
    };

    private sealed class GdiSink(double ox, double oy) : IShapePathSink
    {
        private readonly GraphicsPath _path = new();
        private float _cx, _cy;
        private bool _closed;

        public GraphicsPath Build() => _path;

        public void Begin(double x, double y, bool closed = true)
        {
            _path.StartFigure();
            _cx = (float)(ox + x);
            _cy = (float)(oy + y);
            _closed = closed;
        }

        public void Line(double x, double y)
        {
            float nx = (float)(ox + x), ny = (float)(oy + y);
            _path.AddLine(_cx, _cy, nx, ny);
            _cx = nx; _cy = ny;
        }

        public void Cubic(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            float nx = (float)(ox + x3), ny = (float)(oy + y3);
            _path.AddBezier(_cx, _cy,
                (float)(ox + x1), (float)(oy + y1),
                (float)(ox + x2), (float)(oy + y2),
                nx, ny);
            _cx = nx; _cy = ny;
        }

        public void End()
        {
            if (_closed) _path.CloseFigure();
        }

        public void AddEllipse(double x, double y, double w, double h) =>
            _path.AddEllipse((float)(ox + x), (float)(oy + y), (float)w, (float)h);

        public void AddRoundedRect(double x, double y, double w, double h, double r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2);
            if (r < 0.5)
            {
                _path.AddRectangle(new GdiRectF((float)(ox + x), (float)(oy + y), (float)w, (float)h));
                return;
            }
            float d = (float)(r * 2);
            float fx = (float)(ox + x), fy = (float)(oy + y), fw = (float)w, fh = (float)h;
            _path.StartFigure();
            _path.AddArc(fx, fy, d, d, 180, 90);
            _path.AddArc(fx + fw - d, fy, d, d, 270, 90);
            _path.AddArc(fx + fw - d, fy + fh - d, d, d, 0, 90);
            _path.AddArc(fx, fy + fh - d, d, d, 90, 90);
            _path.CloseFigure();
        }
    }

    private sealed class SvgSink(double ox, double oy) : IShapePathSink
    {
        private readonly StringBuilder _sb = new();
        private bool _closed;

        private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public string Build() => _sb.ToString();

        public void Begin(double x, double y, bool closed = true)
        {
            if (_sb.Length > 0) _sb.Append(' ');
            _sb.Append("M").Append(F(ox + x)).Append(',').Append(F(oy + y));
            _closed = closed;
        }

        public void Line(double x, double y) =>
            _sb.Append(" L").Append(F(ox + x)).Append(',').Append(F(oy + y));

        public void Cubic(double x1, double y1, double x2, double y2, double x3, double y3) =>
            _sb.Append(" C").Append(F(ox + x1)).Append(',').Append(F(oy + y1))
               .Append(' ').Append(F(ox + x2)).Append(',').Append(F(oy + y2))
               .Append(' ').Append(F(ox + x3)).Append(',').Append(F(oy + y3));

        public void End()
        {
            if (_closed) _sb.Append(" Z");
        }

        public void AddEllipse(double x, double y, double w, double h)
        {
            double rx = w / 2, ry = h / 2, cx = ox + x + rx, cy = oy + y + ry;
            if (_sb.Length > 0) _sb.Append(' ');
            _sb.Append("M").Append(F(cx - rx)).Append(',').Append(F(cy))
               .Append(" A").Append(F(rx)).Append(',').Append(F(ry)).Append(" 0 1,0 ").Append(F(cx + rx)).Append(',').Append(F(cy))
               .Append(" A").Append(F(rx)).Append(',').Append(F(ry)).Append(" 0 1,0 ").Append(F(cx - rx)).Append(',').Append(F(cy))
               .Append(" Z");
        }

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

    public static GraphicsPath BuildGdiPath(string key, double x, double y, double w, double h)
    {
        var sink = new GdiSink(x, y);
        Emit(sink, key, Math.Max(4, w), Math.Max(4, h));
        return sink.Build();
    }

    public static string BuildSvgPath(string key, double x, double y, double w, double h)
    {
        var sink = new SvgSink(x, y);
        Emit(sink, key, Math.Max(4, w), Math.Max(4, h));
        return sink.Build();
    }

    private static void EmitPolygon(IShapePathSink s, params (double X, double Y)[] pts)
    {
        s.Begin(pts[0].X, pts[0].Y);
        for (int i = 1; i < pts.Length; i++) s.Line(pts[i].X, pts[i].Y);
        s.End();
    }

    public static void Emit(IShapePathSink s, string key, double w, double h)
    {
        switch (key)
        {
            case "rect":
                s.AddRoundedRect(0, 0, w, h, Math.Min(2, Math.Min(w, h) * 0.08));
                break;
            case "rounded_rect":
                s.AddRoundedRect(0, 0, w, h, Math.Min(10, Math.Min(w, h) * 0.22));
                break;
            case "pill":
                s.AddRoundedRect(0, 0, w, h, Math.Min(w, h) / 2);
                break;
            case "ellipse":
                s.AddEllipse(0, 0, w, h);
                break;
            case "diamond":
                EmitPolygon(s, (w / 2, 0), (w, h / 2), (w / 2, h), (0, h / 2));
                break;
            case "parallelogram":
            {
                double dx = w * 0.16;
                EmitPolygon(s, (dx, 0), (w, 0), (w - dx, h), (0, h));
                break;
            }
            case "trapezoid":
            {
                double dx = w * 0.18;
                EmitPolygon(s, (dx, 0), (w - dx, 0), (w, h), (0, h));
                break;
            }
            case "triangle":
                EmitPolygon(s, (w / 2, 0), (w, h), (0, h));
                break;
            case "triangle_down":
                EmitPolygon(s, (0, 0), (w, 0), (w / 2, h));
                break;
            case "pentagon":
                EmitRegularPolygon(s, 5, w, h, -Math.PI / 2);
                break;
            case "hexagon":
                EmitPolygon(s, (w * 0.2, 0), (w * 0.8, 0), (w, h / 2), (w * 0.8, h), (w * 0.2, h), (0, h / 2));
                break;
            case "octagon":
            {
                double dx = w * 0.29, dy = h * 0.29;
                EmitPolygon(s, (dx, 0), (w - dx, 0), (w, dy), (w, h - dy),
                    (w - dx, h), (dx, h), (0, h - dy), (0, dy));
                break;
            }
            case "star":
            {
                var pts = new (double, double)[10];
                double cx = w / 2, cy = h / 2, rx = w / 2, ry = h / 2;
                for (int i = 0; i < 10; i++)
                {
                    double a = -Math.PI / 2 + i * Math.PI / 5;
                    double r = i % 2 == 0 ? 1.0 : 0.42;
                    pts[i] = (cx + rx * r * Math.Cos(a), cy + ry * r * Math.Sin(a));
                }
                EmitPolygon(s, pts);
                break;
            }
            case "cross":
            {
                double x1 = w * 0.32, x2 = w * 0.68, y1 = h * 0.32, y2 = h * 0.68;
                EmitPolygon(s, (x1, 0), (x2, 0), (x2, y1), (w, y1), (w, y2), (x2, y2),
                    (x2, h), (x1, h), (x1, y2), (0, y2), (0, y1), (x1, y1));
                break;
            }
            case "document":
            {
                double bh = h * 0.84;
                s.Begin(0, 0);
                s.Line(w, 0);
                s.Line(w, bh);
                s.Cubic(w * 0.72, h * 0.70, w * 0.38, h * 1.08, 0, h * 0.88);
                s.End();
                break;
            }
            case "cylinder":
            {
                double ry = Math.Min(h * 0.15, w * 0.25);
                double k = 0.5522847498;
                s.Begin(0, ry);
                s.Cubic(0, ry - ry * k, w / 2 - w / 2 * k, 0, w / 2, 0);
                s.Cubic(w / 2 + w / 2 * k, 0, w, ry - ry * k, w, ry);
                s.Line(w, h - ry);
                s.Cubic(w, h - ry + ry * k, w / 2 + w / 2 * k, h, w / 2, h);
                s.Cubic(w / 2 - w / 2 * k, h, 0, h - ry + ry * k, 0, h - ry);
                s.End();
                s.Begin(0, ry, closed: false);
                s.Cubic(0, ry + ry * k, w / 2 - w / 2 * k, 2 * ry, w / 2, 2 * ry);
                s.Cubic(w / 2 + w / 2 * k, 2 * ry, w, ry + ry * k, w, ry);
                s.End();
                break;
            }
            case "subprocess":
            {
                s.AddRoundedRect(0, 0, w, h, Math.Min(4, Math.Min(w, h) * 0.1));
                double inset = Math.Max(4, w * 0.12);
                s.Begin(inset, 0, closed: false); s.Line(inset, h); s.End();
                s.Begin(w - inset, 0, closed: false); s.Line(w - inset, h); s.End();
                break;
            }
            case "cloud":
            {
                s.Begin(w * 0.25, h * 0.82);
                s.Cubic(w * 0.04, h * 0.82, 0, h * 0.62, w * 0.09, h * 0.48);
                s.Cubic(w * 0.07, h * 0.26, w * 0.24, h * 0.14, w * 0.38, h * 0.22);
                s.Cubic(w * 0.46, h * 0.02, w * 0.72, h * 0.04, w * 0.78, h * 0.24);
                s.Cubic(w * 0.96, h * 0.24, w * 1.02, h * 0.48, w * 0.90, h * 0.62);
                s.Cubic(w * 0.95, h * 0.78, w * 0.82, h * 0.86, w * 0.70, h * 0.82);
                s.Cubic(w * 0.56, h * 0.90, w * 0.38, h * 0.90, w * 0.25, h * 0.82);
                s.End();
                break;
            }
            case "arrow_right":
            {
                double head = Math.Min(w * 0.36, h * 0.65);
                double y1 = h * 0.24, y2 = h * 0.76;
                EmitPolygon(s, (0, y1), (w - head, y1), (w - head, 0), (w, h / 2), (w - head, h), (w - head, y2), (0, y2));
                break;
            }
            case "arrow_left":
            {
                double head = Math.Min(w * 0.36, h * 0.65);
                double y1 = h * 0.24, y2 = h * 0.76;
                EmitPolygon(s, (0, h / 2), (head, 0), (head, y1), (w, y1), (w, y2), (head, y2), (head, h));
                break;
            }
            case "arrow_double":
            {
                double head = Math.Min(w * 0.28, h * 0.58);
                double y1 = h * 0.26, y2 = h * 0.74;
                EmitPolygon(s, (0, h / 2), (head, 0), (head, y1), (w - head, y1), (w - head, 0),
                    (w, h / 2), (w - head, h), (w - head, y2), (head, y2), (head, h));
                break;
            }
            case "callout":
            {
                double bh = h * 0.78;
                double r = Math.Min(10, Math.Min(w, bh) * 0.22);
                double k = r * 0.5522847498;
                s.Begin(r, 0);
                s.Line(w - r, 0);
                s.Cubic(w - r + k, 0, w, r - k, w, r);
                s.Line(w, bh - r);
                s.Cubic(w, bh - r + k, w - r + k, bh, w - r, bh);
                s.Line(w * 0.34, bh);
                s.Line(w * 0.16, h);
                s.Line(w * 0.20, bh);
                s.Line(r, bh);
                s.Cubic(r - k, bh, 0, bh - r + k, 0, bh - r);
                s.Line(0, r);
                s.Cubic(0, r - k, r - k, 0, r, 0);
                s.End();
                break;
            }
            case "brace_left":
            {
                s.Begin(w * 0.85, 0, closed: false);
                s.Cubic(w * 0.42, 0, w * 0.48, h * 0.12, w * 0.48, h * 0.34);
                s.Cubic(w * 0.48, h * 0.44, w * 0.34, h * 0.50, w * 0.12, h * 0.50);
                s.Cubic(w * 0.34, h * 0.50, w * 0.48, h * 0.56, w * 0.48, h * 0.66);
                s.Cubic(w * 0.48, h * 0.88, w * 0.42, h, w * 0.85, h);
                s.End();
                break;
            }
            case "brace_right":
            {
                s.Begin(w * 0.15, 0, closed: false);
                s.Cubic(w * 0.58, 0, w * 0.52, h * 0.12, w * 0.52, h * 0.34);
                s.Cubic(w * 0.52, h * 0.44, w * 0.66, h * 0.50, w * 0.88, h * 0.50);
                s.Cubic(w * 0.66, h * 0.50, w * 0.52, h * 0.56, w * 0.52, h * 0.66);
                s.Cubic(w * 0.52, h * 0.88, w * 0.58, h, w * 0.15, h);
                s.End();
                break;
            }
            default:
                s.AddRoundedRect(0, 0, w, h, Math.Min(10, Math.Min(w, h) * 0.22));
                break;
        }
    }

    private static void EmitRegularPolygon(IShapePathSink s, int sides, double w, double h, double startAngle)
    {
        var pts = new (double, double)[sides];
        double cx = w / 2, cy = h / 2, rx = w / 2, ry = h / 2;
        for (int i = 0; i < sides; i++)
        {
            double a = startAngle + i * 2 * Math.PI / sides;
            pts[i] = (cx + rx * Math.Cos(a), cy + ry * Math.Sin(a));
        }
        EmitPolygon(s, pts);
    }
}
