using System.Collections.ObjectModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace MyWorkTodos;

public sealed partial class MainPage : Page
{
    private const string McpEnabledKey = "mcp_enabled";

    private readonly TodoRepository _repo = new();
    private readonly McpServer _mcp;
    private readonly List<TodoItem> _items = new();
    private bool _updatingMcpSwitch;
    private TodoItem? _selected;
    private Storyboard? _filterSliderAnim;
    private bool _isFilterAnimating;

    public ObservableCollection<TodoGroup> Groups { get; } = new();

    public MainPage()
    {
        InitializeComponent();

        _items.AddRange(_repo.GetAll());
        RefreshList();

        // MCP 通过接口改了数据后，回到 UI 线程重新加载
        _mcp = new McpServer(_repo);
        _mcp.DataChanged += () => DispatcherQueue.TryEnqueue(ReloadFromDb);

        // MCP 每次启动都默认关闭，需要时手动打开
        Unloaded += (_, _) => _mcp.Stop();
    }

    private string CurrentFilter { get; set; } = "pending";
    private Priority? _priorityFilter;

    private void OnPriorityFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PriorityFilterBox is null || !IsLoaded) return;
        var next = ((PriorityFilterBox.SelectedItem as ComboBoxItem)?.Tag as string) switch
        {
            "high" => (Priority?)Priority.High,
            "normal" => Priority.Normal,
            "low" => Priority.Low,
            _ => null
        };
        if (_priorityFilter == next) return;
        _priorityFilter = next;
        RefreshList();
    }

    // ---------- 响应式网格 ----------

    private const double MinCardWidth = 390;

    private void OnListLoaded(object sender, RoutedEventArgs e) => UpdateGridColumns();

    private void OnListSizeChanged(object sender, SizeChangedEventArgs e) => UpdateGridColumns();

    private void OnGroupListLoaded(object sender, RoutedEventArgs e) => UpdateGridColumns();

    /// <summary>按可用宽度计算列数，并把剩余宽度平均分给各列，使卡片铺满一行。</summary>
    private void UpdateGridColumns()
    {
        var usable = TodoScroll.ViewportWidth;
        if (usable <= 0) usable = TodoScroll.ActualWidth - 20;
        if (usable <= 0) return;

        var columns = Math.Max(1, (int)(usable / MinCardWidth));
        var itemWidth = Math.Floor(usable / columns);
        foreach (var panel in FindDescendants<ItemsWrapGrid>(GroupList))
            panel.ItemWidth = itemWidth;
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindDescendants<T>(child))
                yield return nested;
        }
    }

    // ---------- MCP 开关 ----------

    private void OnMcpToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingMcpSwitch) return;
        SetMcpEnabled(McpSwitch.IsOn, persist: true);
    }

    private void SetMcpEnabled(bool enable, bool persist)
    {
        try
        {
            if (enable) _mcp.Start(); else _mcp.Stop();
        }
        catch (Exception ex)
        {
            ShowError($"{(enable ? "开启" : "关闭")} MCP 失败：{ex.Message}");
            enable = _mcp.IsRunning;
        }

        _updatingMcpSwitch = true;
        McpSwitch.IsOn = enable;
        _updatingMcpSwitch = false;
        McpStatusDot.Fill = new SolidColorBrush(enable
            ? Windows.UI.Color.FromArgb(255, 123, 95, 231)
            : Windows.UI.Color.FromArgb(255, 196, 196, 204));

        // 用户手动开启成功后，弹出连接信息（启动时自动恢复不弹）
        if (enable && persist && _mcp.IsRunning) _ = ShowMcpInfoAsync();
    }

    /// <summary>弹出框展示 MCP 地址和客户端配置，均可一键复制。</summary>
    private async Task ShowMcpInfoAsync()
    {
        var endpoint = _mcp.Endpoint;
        var config = "{\n  \"mcpServers\": {\n    \"my-work-todos\": {\n      \"url\": \"" + endpoint + "\"\n    }\n  }\n}";

        // 发给 AI 应用（Codex / Antigravity / Grok Build 等）的提示词，让它自己完成添加
        var prompt =
            "请帮我把下面这个本机 MCP 服务添加到你的 MCP 配置中，添加后重新加载并验证连接：\n" +
            "\n" +
            "- 名称：my-work-todos\n" +
            "- 传输方式：Streamable HTTP（远程 HTTP，不是 stdio）\n" +
            $"- 地址：{endpoint}\n" +
            "- 认证：不需要（不要设置 token / header / OAuth），该服务只监听本机 127.0.0.1\n" +
            "\n" +
            "JSON 配置参考（如果你的应用使用其他格式，例如 TOML，请按你的格式转换）：\n" +
            config + "\n" +
            "\n" +
            "添加完成后请调用 list_todos 工具验证是否连通。\n" +
            "可用工具：list_todos、get_todo、create_todo、update_todo、set_todo_done、delete_todo。\n" +
            "注意：事项 id 是 26 位 ULID；delete_todo 是不可恢复的物理删除，必须先征得我的同意并传 confirm=true。";

        var panel = new StackPanel { Spacing = 16, Width = 480 };
        panel.Children.Add(new TextBlock
        {
            Text = "MCP 已开启。仅本机应用可访问，无需授权。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75
        });
        panel.Children.Add(CopyRow("MCP 地址", endpoint, lines: 1));
        panel.Children.Add(CopyRow("提示词（发给 Codex / Antigravity / Grok Build 等，让它自动添加）", prompt, lines: 15, wrap: true));
        panel.Children.Add(CopyRow("客户端配置（JSON）", config, lines: 6));

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "MCP 连接信息",
            Content = new ScrollViewer
            {
                Content = panel,
                MaxHeight = 430,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(0, 0, 14, 0)
            },
            CloseButtonText = "知道了",
            DefaultButton = ContentDialogButton.Close
        };
        await dialog.ShowAsync();
    }

    private static StackPanel CopyRow(string header, string text, int lines, bool wrap = false)
    {
        var multiline = lines > 1;
        var box = new TextBox
        {
            Header = header,
            AcceptsReturn = multiline,                              // 必须先于 Text，否则换行会被截断
            Text = text.Replace("\r\n", "\r").Replace('\n', '\r'), // TextBox 用 \r 作为换行
            IsReadOnly = true,
            TextWrapping = wrap || !multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            FontFamily = wrap ? new Microsoft.UI.Xaml.Media.FontFamily("Microsoft YaHei UI")
                              : new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            FontSize = wrap ? 13 : 14,
            MinHeight = multiline ? lines * 19 + 14 : 0,
            MaxHeight = multiline ? lines * 19 + 14 : double.PositiveInfinity
        };

        var copyText = new TextBlock { Text = "复制" };
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(14, 5, 14, 5),
            CornerRadius = new CornerRadius(6),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { new FontIcon { Glyph = "\uE8C8", FontSize = 12 }, copyText }
            }
        };
        button.Click += async (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(text);
            Clipboard.SetContent(data);
            copyText.Text = "已复制";
            await Task.Delay(1500);
            copyText.Text = "复制";
        };

        var row = new StackPanel { Spacing = 6 };
        row.Children.Add(box);
        row.Children.Add(button);
        return row;
    }

    /// <summary>从数据库重新加载全部事项（手动刷新，或 MCP 修改数据后调用）。</summary>
    private void ReloadFromDb()
    {
        List<TodoItem> all;
        try
        {
            all = _repo.GetAll();
        }
        catch (Exception ex)
        {
            ShowError($"刷新失败：{ex.Message}");
            return;
        }

        _items.Clear();
        _items.AddRange(all);
        RefreshList();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => ReloadFromDb();

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => RefreshList();

    // ---------- 列表交互 ----------

    private static TodoItem? ItemOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as TodoItem;

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;

        // TwoWay 绑定已更新 IsDone（同时同步 Status），这里记录完成时间并保存
        item.CompletedAt = item.IsDone ? DateTime.Now : null;
        Persist(() => _repo.Update(item));
        DispatcherQueue.TryEnqueue(RefreshList);
    }

    private void OnStatusPillClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor || ItemOf(anchor) is not { } item) return;

        var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var status in new[] { TodoStatus.Pending, TodoStatus.InProgress, TodoStatus.Done })
        {
            var menuItem = new MenuFlyoutItem
            {
                Text = Converters.StatusText(status),
                Icon = item.Status == status ? new FontIcon { Glyph = "\uE73E" } : null
            };
            menuItem.Click += (_, _) => SetItemStatus(item, status);
            flyout.Items.Add(menuItem);
        }
        flyout.ShowAt(anchor);
    }

    private void SetItemStatus(TodoItem item, TodoStatus next)
    {
        if (item.Status == next) return;
        item.Status = next;
        item.CompletedAt = next == TodoStatus.Done ? DateTime.Now : null;
        Persist(() => _repo.Update(item));
        DispatcherQueue.TryEnqueue(RefreshList);
    }

    private void OnItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemOf(sender) is { IsDone: false } item) _ = EditAsync(item);
    }

    /// <summary>复制 MCP 任务提示词到剪贴板，图标短暂变为对勾作为反馈。</summary>
    private async void OnCopyIdClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;

        var prompt = $"请通过 my-work-todos MCP 服务的 get_todo 工具读取待办事项 {item.Id} 的完整详情（含正文与图片），并严格按照事项中的具体要求执行并完成相关任务。";
        var data = new DataPackage();
        data.SetText(prompt);
        Clipboard.SetContent(data);

        if (sender is Button { Content: FontIcon icon })
        {
            icon.Glyph = "\uE73E";   // 对勾
            await Task.Delay(1200);
            icon.Glyph = "\uE8C8";   // 复制
        }
    }

    private bool _detailDialogOpen;

    private async void OnDetailClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item || _detailDialogOpen) return;

        _detailDialogOpen = true;
        try
        {
            var dialog = new TodoDetailDialog(XamlRoot, item);
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            ShowError($"打开详情失败：{ex.Message}");
        }
        finally
        {
            _detailDialogOpen = false;
        }
    }

    /// <summary>操作按钮上的双击不要冒泡到卡片，避免同时打开编辑框。</summary>
    private void OnSuppressDoubleTap(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { IsDone: false } item) _ = EditAsync(item);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Delete(item);
    }

    private void OnCardPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) item.IsPointerOver = true;
    }

    private void OnCardPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) item.IsPointerOver = false;
    }

    private void OnCardPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        Select(item);
    }

    private void Select(TodoItem? item)
    {
        if (ReferenceEquals(_selected, item)) return;
        if (_selected is not null) _selected.IsSelected = false;
        _selected = item;
        if (_selected is not null) _selected.IsSelected = true;
    }

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_selected is not { } item || _deleteDialogOpen || _detailDialogOpen) return;

        switch (e.Key)
        {
            case VirtualKey.Delete:
                Delete(item);
                e.Handled = true;
                break;
            case VirtualKey.F2:
                if (!item.IsDone) _ = EditAsync(item);
                e.Handled = true;
                break;
        }
    }

    private void OnFilterBarLoaded(object sender, RoutedEventArgs e) => UpdateFilterSlider(animate: false);

    private void OnFilterBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isFilterAnimating)
            UpdateFilterSlider(animate: false);
    }

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button clicked) return;

        var next = (string)clicked.Tag;
        if (next == CurrentFilter) return;

        var fromX = FilterSliderTransform.X;
        var fromWidth = FilterSlider.ActualWidth > 0 ? FilterSlider.ActualWidth : FilterSlider.Width;

        CurrentFilter = next;
        UpdateFilterTextColors();
        RefreshList();

        // 等列表刷新完成后的下一帧再启动滑块动画，避免重建卡片占用 UI 线程吞掉动画帧
        DispatcherQueue.TryEnqueue(() => UpdateFilterSlider(animate: true, fromX, fromWidth));
    }

    private void UpdateFilterTextColors()
    {
        var activeBrush = new SolidColorBrush(Microsoft.UI.Colors.White);
        var inactiveBrush = (Brush)Application.Current.Resources["InkSecondaryBrush"];

        AllFilterText.Foreground = CurrentFilter == "all" ? activeBrush : inactiveBrush;
        PendingFilterText.Foreground = CurrentFilter == "pending" ? activeBrush : inactiveBrush;
        InProgressFilterText.Foreground = CurrentFilter == "in_progress" ? activeBrush : inactiveBrush;
        DoneFilterText.Foreground = CurrentFilter == "done" ? activeBrush : inactiveBrush;
    }

    private void UpdateFilterSlider(bool animate, double? fromXOverride = null, double? fromWidthOverride = null)
    {
        UpdateFilterTextColors();

        var active = CurrentFilter switch
        {
            "all" => AllFilter,
            "in_progress" => InProgressFilter,
            "done" => DoneFilter,
            _ => PendingFilter
        };
        if (active.ActualWidth <= 0) return;

        var targetX = active.TransformToVisual(FilterBar).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        var targetWidth = active.ActualWidth;

        if (!animate || double.IsNaN(FilterSlider.Width) || FilterSlider.Width <= 0)
        {
            _isFilterAnimating = false;
            _filterSliderAnim?.Stop();
            _filterSliderAnim = null;
            FilterSlider.Width = targetWidth;
            FilterSliderTransform.X = targetX;
            return;
        }

        var currentX = fromXOverride ?? FilterSliderTransform.X;
        var currentWidth = fromWidthOverride is > 0
            ? fromWidthOverride.Value
            : (FilterSlider.ActualWidth > 0 ? FilterSlider.ActualWidth : targetWidth);

        _filterSliderAnim?.Stop();
        FilterSliderTransform.X = currentX;
        FilterSlider.Width = currentWidth;

        var duration = new Duration(TimeSpan.FromMilliseconds(260));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var animX = new DoubleAnimation
        {
            From = currentX,
            To = targetX,
            Duration = duration,
            EasingFunction = ease
        };
        Storyboard.SetTarget(animX, FilterSliderTransform);
        Storyboard.SetTargetProperty(animX, "X");

        var animW = new DoubleAnimation
        {
            From = currentWidth,
            To = targetWidth,
            Duration = duration,
            EasingFunction = ease,
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(animW, FilterSlider);
        Storyboard.SetTargetProperty(animW, "Width");

        var sb = new Storyboard();
        sb.Children.Add(animX);
        sb.Children.Add(animW);
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_filterSliderAnim, sb)) return;
            _isFilterAnimating = false;
            _filterSliderAnim = null;
            sb.Stop();
            FilterSliderTransform.X = targetX;
            FilterSlider.Width = targetWidth;
        };
        _filterSliderAnim = sb;
        _isFilterAnimating = true;
        sb.Begin();
    }

    // ---------- 删除 / 清除 ----------

    private bool _deleteDialogOpen;

    private async void Delete(TodoItem item)
    {
        if (_deleteDialogOpen) return; // 同一时间只允许一个对话框（ContentDialog 限制）
        _deleteDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "删除待办",
                Content = $"确定要删除“{item.Title}”吗？\n删除后无法恢复。",
                PrimaryButtonText = "删除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        }
        finally
        {
            _deleteDialogOpen = false;
        }

        // 确认后物理删除
        Persist(() => _repo.Delete(item.Id));
        if (ReferenceEquals(_selected, item)) Select(null);
        _items.Remove(item);
        RefreshList();
    }

    // ---------- 编辑 / 新建 ----------

    private async Task EditAsync(TodoItem item)
    {
        if (item.IsDone) return;

        var dialog = new TodoEditorDialog(XamlRoot, item, isNew: false);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        dialog.ApplyTo(item);
        Persist(() => _repo.Update(item));
        RefreshList();
    }

    /// <summary>点击“新建”：打开图文编辑器创建待办。</summary>
    private async void OnNewClick(object sender, RoutedEventArgs e)
    {
        var draft = new TodoItem();

        var dialog = new TodoEditorDialog(XamlRoot, draft, isNew: true);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        dialog.ApplyTo(draft);
        Persist(() => _repo.Insert(draft));
        _items.Add(draft);
        RefreshList();
    }

    // ---------- 刷新 / 保存 ----------

    private void RefreshList()
    {
        foreach (var item in _items)
            item.IsPointerOver = false;

        IEnumerable<TodoItem> query = CurrentFilter switch
        {
            "pending" => _items.Where(i => i.Status == TodoStatus.Pending),
            "in_progress" => _items.Where(i => i.Status == TodoStatus.InProgress),
            "done" => _items.Where(i => i.Status == TodoStatus.Done),
            _ => _items
        };

        if (_priorityFilter is { } prio)
            query = query.Where(i => i.Priority == prio);

        var keyword = SearchBox?.Text?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            query = query.Where(i =>
                i.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                i.ContentText.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var listed = query.ToList();
        if (_selected is not null && !listed.Contains(_selected))
            Select(null);

        Groups.Clear();
        foreach (var day in listed.GroupBy(i => i.CreatedAt.Date).OrderByDescending(g => g.Key))
        {
            var group = new TodoGroup
            {
                Header = Converters.CreatedGroupHeader(day.Key),
                CountText = $"{day.Count()} 项"
            };
            foreach (var item in day.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id, StringComparer.Ordinal))
                group.Items.Add(item);
            Groups.Add(group);
        }

        UpdateHeader();
        UpdateEmptyState();
        DispatcherQueue.TryEnqueue(UpdateGridColumns);
    }

    private void UpdateHeader()
    {
        var total = _items.Count;
        var pending = _items.Count(i => i.Status == TodoStatus.Pending);
        var inProgress = _items.Count(i => i.Status == TodoStatus.InProgress);
        var done = _items.Count(i => i.Status == TodoStatus.Done);

        var pendingText = $"待处理 {pending}";
        var inProgressText = $"进行中 {inProgress}";
        var doneText = $"已完成 {done}";
        var allText = $"全部 {total}";

        var changed = PendingFilterText.Text != pendingText
            || InProgressFilterText.Text != inProgressText
            || DoneFilterText.Text != doneText
            || AllFilterText.Text != allText;

        PendingFilterText.Text = pendingText;
        InProgressFilterText.Text = inProgressText;
        DoneFilterText.Text = doneText;
        AllFilterText.Text = allText;

        if (changed)
            DispatcherQueue.TryEnqueue(() => UpdateFilterSlider(animate: false));
    }

    private void UpdateEmptyState()
    {
        var empty = Groups.Count == 0;
        EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (!empty) return;

        if (_priorityFilter is not null || !string.IsNullOrWhiteSpace(SearchBox?.Text))
        {
            (EmptyIcon.Glyph, EmptyText.Text, EmptyHint.Text) =
                ("\uE721", "没有符合筛选条件的事项", "试试切换状态、优先级或清空搜索关键词");
            return;
        }

        (EmptyIcon.Glyph, EmptyText.Text, EmptyHint.Text) = CurrentFilter switch
        {
            "pending" when _items.Count > 0 => ("\uE930", "没有待处理的事项", "所有事项都已开始或完成"),
            "in_progress" => ("\uE768", "没有进行中的事项", "点击卡片底部状态标签可切换为进行中"),
            "done" => ("\uE73E", "还没有已完成的事项", "完成后会出现在这里"),
            _ => ("\uE7C3", "还没有待办事项", "点击右上角“新建”添加第一条吧")
        };
    }

    /// <summary>执行数据库写入，失败时显示错误提示条。</summary>
    private void Persist(Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex)
        {
            ShowError($"保存失败：{ex.Message}");
        }
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }
}

