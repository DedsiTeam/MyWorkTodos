namespace MyWorkTodos;

public sealed record CanvasDocument(string Id, string Title, string Description, DateTimeOffset UpdatedAt)
{
    public string UpdatedText => $"更新于 {UpdatedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
}
