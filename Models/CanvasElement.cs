using System.Text.Json.Serialization;

namespace MyWorkTodos;

internal enum ElementKind { Note, Text, Rectangle, Arrow }

// 元素使用世界坐标。箭头保存两端的元素 ID，移动卡片时自动更新端点。
internal sealed record CanvasElement(
    string Id, ElementKind Kind, double X, double Y, double Width, double Height,
    string Text, int Color, string? From = null, string? To = null)
{
    public bool Contains(double x, double y) =>
        x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

internal sealed record CanvasView(double X = 0, double Y = 0, double Zoom = 1);

[JsonSerializable(typeof(CanvasElement))]
internal partial class CanvasJson : JsonSerializerContext { }
