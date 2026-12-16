using System.Collections.ObjectModel;

namespace MyWorkTodos;

/// <summary>同一天创建的待办分组。</summary>
public sealed class TodoGroup
{
    public string Header { get; set; } = "";
    public string CountText { get; set; } = "";
    public ObservableCollection<TodoItem> Items { get; } = new();
}
