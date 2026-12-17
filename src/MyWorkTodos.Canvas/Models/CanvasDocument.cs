namespace MyWorkTodos;

public sealed record CanvasFolder(string Id, string Name, int CanvasCount = 0, string? ParentId = null);

public sealed record CanvasDocument(
    string Id, string Title, string Description, DateTimeOffset UpdatedAt,
    string? FolderId = null, string? FolderName = null)
{
    public string UpdatedText => $"更新于 {UpdatedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
    public bool HasFolder => !string.IsNullOrEmpty(FolderName);
}
