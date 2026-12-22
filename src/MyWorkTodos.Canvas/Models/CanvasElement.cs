using System.Text.Json.Serialization;

namespace MyWorkTodos;

public enum ElementKind { Note, Text, Rectangle, Arrow, Ellipse, Diamond, Image, Todo, Container, Ddd }

public enum CanvasTextAlign { Left, Center, Right }

public enum CanvasVerticalAlign { Top, Center, Bottom }

// 元素使用世界坐标。箭头保存两端的元素 ID，移动卡片时自动更新端点。
// 新增样式字段均带默认值，向后兼容旧版 JSON 数据。
public sealed record CanvasElement(
    string Id, ElementKind Kind, double X, double Y, double Width, double Height,
    string Text, int Color, string? From = null, string? To = null,
    string? FillHex = null, string? TextHex = null,
    double? FontSize = null, string? FontFamily = null,
    bool Bold = false, CanvasTextAlign? TextAlign = null,
    CanvasVerticalAlign? TextVAlign = null, int ZIndex = 0,
    double? StrokeWidth = null, bool Dashed = false, bool Bidirectional = false,
    string? ShapeType = null, bool Animated = false, string? BorderHex = null,
    string? ImagePath = null, string? TodoTitle = null,
    string? TodoStatusLabel = null, string? TodoPriorityLabel = null,
    string? TodoId = null, string? GroupId = null, bool Locked = false)
{
    public bool Contains(double x, double y) =>
        x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

public sealed record CanvasView(double X = 0, double Y = 0, double Zoom = 1);

[JsonSerializable(typeof(CanvasElement))]
public partial class CanvasJson : JsonSerializerContext { }
