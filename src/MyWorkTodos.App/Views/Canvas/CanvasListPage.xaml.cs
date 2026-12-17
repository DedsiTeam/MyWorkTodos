using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MyWorkTodos;

public sealed partial class CanvasListPage : Page
{
    private const string AllFolderTag = "__all__";
    private const string UncatFolderTag = "__none__";

    private CanvasRepository? _repository;
    private List<CanvasFolder> _folders = [];
    private List<CanvasDocument> _documents = [];
    private List<CanvasDocument> _visibleDocuments = [];
    private readonly HashSet<string> _collapsedFolders = [];
    private readonly HashSet<string> _selectedCanvasIds = [];
    private readonly Dictionary<string, Border> _cardBorders = [];
    private readonly Dictionary<string, Border> _checkBadges = [];
    private bool _multiSelectMode;
    private string _selectedFolder = AllFolderTag;
    private CanvasRepository Repository => _repository ??= new();

    public CanvasListPage()
    {
        InitializeComponent();
        Refresh();
    }

    private void Refresh(Action? change = null)
    {
        try
        {
            change?.Invoke();
            _folders = Repository.GetFolders();
            _documents = Repository.GetAll();
            if (_selectedFolder != AllFolderTag && _selectedFolder != UncatFolderTag &&
                !_folders.Any(f => f.Id == _selectedFolder))
            {
                _selectedFolder = AllFolderTag;
            }
            ErrorBar.IsOpen = false;
            RenderFolders();
            Filter();
        }
        catch (Exception ex)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private HashSet<string> CollectSubtreeIds(string rootId)
    {
        var result = new HashSet<string> { rootId };
        var queue = new Queue<string>();
        queue.Enqueue(rootId);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var child in _folders.Where(f => f.ParentId == cur))
                if (result.Add(child.Id)) queue.Enqueue(child.Id);
        }
        return result;
    }

    private int SubtreeCanvasCount(string folderId)
    {
        var ids = CollectSubtreeIds(folderId);
        return _documents.Count(d => d.FolderId != null && ids.Contains(d.FolderId));
    }

    private List<(CanvasFolder Folder, int Depth)> FlattenFolderTree(HashSet<string>? excludeIds = null)
    {
        var result = new List<(CanvasFolder, int)>();
        var validIds = _folders.Select(f => f.Id).ToHashSet();

        void Visit(string? parentId, int depth)
        {
            var children = parentId is null
                ? _folders.Where(f => string.IsNullOrEmpty(f.ParentId) || !validIds.Contains(f.ParentId))
                : _folders.Where(f => f.ParentId == parentId);
            foreach (var f in children)
            {
                if (excludeIds != null && excludeIds.Contains(f.Id)) continue;
                result.Add((f, depth));
                Visit(f.Id, depth + 1);
            }
        }

        Visit(null, 0);
        return result;
    }

    private void RenderFolders()
    {
        var accent = (Brush)Application.Current.Resources["AccentBrush"];
        var accentSoft = (Brush)Application.Current.Resources["AccentSoftBrush"];
        var inkPrimary = (Brush)Application.Current.Resources["InkPrimaryBrush"];
        var inkSecondary = (Brush)Application.Current.Resources["InkSecondaryBrush"];
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        AllFolderCount.Text = _documents.Count.ToString();
        UncatFolderCount.Text = _documents.Count(d => string.IsNullOrEmpty(d.FolderId)).ToString();

        void StyleBuiltIn(Button btn, FontIcon icon, TextBlock text, bool active)
        {
            btn.Background = active ? accentSoft : transparent;
            icon.Foreground = text.Foreground = active ? accent : inkPrimary;
            text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        StyleBuiltIn(AllFolderButton, AllFolderIcon, AllFolderText, _selectedFolder == AllFolderTag);
        StyleBuiltIn(UncatFolderButton, UncatFolderIcon, UncatFolderText, _selectedFolder == UncatFolderTag);

        FolderListHost.Children.Clear();
        if (_folders.Count == 0)
        {
            FolderListHost.Children.Add(new TextBlock
            {
                Text = "点击右上角 + 新建文件夹",
                FontSize = 12,
                Foreground = inkSecondary,
                Margin = new(10, 8, 10, 0)
            });
            return;
        }

        var validIds = _folders.Select(f => f.Id).ToHashSet();

        void RenderBranch(string? parentId, int depth)
        {
            var children = parentId is null
                ? _folders.Where(f => string.IsNullOrEmpty(f.ParentId) || !validIds.Contains(f.ParentId)).ToList()
                : _folders.Where(f => f.ParentId == parentId).ToList();

            foreach (var folder in children)
            {
                bool hasChildren = _folders.Any(f => f.ParentId == folder.Id);
                bool collapsed = _collapsedFolders.Contains(folder.Id);
                bool active = _selectedFolder == folder.Id;

                var row = new Grid { ColumnSpacing = 4 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                if (hasChildren)
                {
                    var chevronBtn = new Button
                    {
                        Width = 18, Height = 18, Padding = new(0), CornerRadius = new(4),
                        Background = transparent, BorderThickness = new(0),
                        Content = new FontIcon
                        {
                            Glyph = collapsed ? "\uE76C" : "\uE70D",
                            FontSize = 9, Foreground = inkSecondary
                        }
                    };
                    chevronBtn.Click += (_, _) =>
                    {
                        if (!_collapsedFolders.Add(folder.Id)) _collapsedFolders.Remove(folder.Id);
                        RenderFolders();
                    };
                    Grid.SetColumn(chevronBtn, 0);
                    row.Children.Add(chevronBtn);
                }

                var icon = new FontIcon
                {
                    Glyph = "\uE8B7", FontSize = 14, Margin = new(0, 0, 4, 0),
                    Foreground = active ? accent : inkSecondary,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var name = new TextBlock
                {
                    Text = folder.Name, FontSize = 13,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = active ? accent : inkPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var countBadge = new Border
                {
                    Background = (Brush)Application.Current.Resources["SubtleSurfaceBrush"],
                    CornerRadius = new(8), Padding = new(6, 1, 6, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = SubtreeCanvasCount(folder.Id).ToString(),
                        FontSize = 11, Foreground = inkSecondary
                    }
                };

                Button ActionBtn(string glyph, string tip, Func<Task> action)
                {
                    var b = new Button
                    {
                        Width = 22, Height = 22, Padding = new(0), CornerRadius = new(5),
                        Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                        Content = new FontIcon { Glyph = glyph, FontSize = 10, Foreground = inkSecondary },
                        Visibility = Visibility.Collapsed
                    };
                    ToolTipService.SetToolTip(b, tip);
                    b.Click += async (_, _) => await action();
                    return b;
                }

                var addSubBtn = ActionBtn("\uE710", "新建子文件夹", () => EditFolderAsync(null, defaultParentId: folder.Id));
                var editBtn = ActionBtn("\uE70F", "重命名 / 移动目录", () => EditFolderAsync(folder));
                var delBtn = ActionBtn("\uE74D", "删除文件夹", () => DeleteFolderAsync(folder));

                Grid.SetColumn(icon, 1);
                Grid.SetColumn(name, 2);
                Grid.SetColumn(countBadge, 3);
                Grid.SetColumn(addSubBtn, 4);
                Grid.SetColumn(editBtn, 5);
                Grid.SetColumn(delBtn, 6);
                row.Children.Add(icon);
                row.Children.Add(name);
                row.Children.Add(countBadge);
                row.Children.Add(addSubBtn);
                row.Children.Add(editBtn);
                row.Children.Add(delBtn);

                var itemBorder = new Border
                {
                    Height = 34,
                    CornerRadius = new(8),
                    Margin = new(depth * 14, 0, 0, 0),
                    Padding = new(4, 0, 6, 0),
                    Background = active ? accentSoft : transparent,
                    Child = row
                };
                itemBorder.PointerEntered += (_, _) =>
                {
                    if (!active) itemBorder.Background = (Brush)Application.Current.Resources["SubtleSurfaceBrush"];
                    countBadge.Visibility = Visibility.Collapsed;
                    addSubBtn.Visibility = editBtn.Visibility = delBtn.Visibility = Visibility.Visible;
                };
                itemBorder.PointerExited += (_, _) =>
                {
                    itemBorder.Background = active ? accentSoft : transparent;
                    countBadge.Visibility = Visibility.Visible;
                    addSubBtn.Visibility = editBtn.Visibility = delBtn.Visibility = Visibility.Collapsed;
                };
                itemBorder.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(itemBorder).Properties.IsLeftButtonPressed) return;
                    if (_selectedFolder == folder.Id) return;
                    _selectedFolder = folder.Id;
                    RenderFolders();
                    Filter();
                };

                FolderListHost.Children.Add(itemBorder);
                if (hasChildren && !collapsed)
                    RenderBranch(folder.Id, depth + 1);
            }
        }

        RenderBranch(null, 0);
    }

    private void OnSelectFolder(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || tag == _selectedFolder) return;
        _selectedFolder = tag;
        RenderFolders();
        Filter();
    }

    private void Filter()
    {
        List<CanvasDocument> results;
        if (_selectedFolder == AllFolderTag)
            results = _documents;
        else if (_selectedFolder == UncatFolderTag)
            results = _documents.Where(d => string.IsNullOrEmpty(d.FolderId)).ToList();
        else
        {
            var subtree = CollectSubtreeIds(_selectedFolder);
            results = _documents.Where(d => d.FolderId != null && subtree.Contains(d.FolderId)).ToList();
        }

        CurrentFolderTitle.Text = _selectedFolder switch
        {
            AllFolderTag => "全部画布",
            UncatFolderTag => "未分类",
            _ => _folders.FirstOrDefault(f => f.Id == _selectedFolder)?.Name ?? "全部画布"
        };

        _visibleDocuments = results;
        _selectedCanvasIds.RemoveWhere(id => !results.Any(d => d.Id == id));
        _cardBorders.Clear();
        _checkBadges.Clear();
        Cards.ItemsSource = results;
        CountLabel.Text = results.Count.ToString();
        Empty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyIcon.Glyph = "\uECAA";
        EmptyTitle.Text = _selectedFolder == AllFolderTag ? "还没有画布" : "当前目录下还没有画布";
        EmptyAction.Content = "新建画布";
        UpdateBatchUi();
        Scroller.ChangeView(null, 0, null, true);
    }

    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Border { Tag: string id } border)
        {
            _cardBorders[id] = border;
            ApplyCardSelectionVisual(id);
        }
    }

    private void OnCheckBadgeLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Border { Tag: string id } badge)
        {
            _checkBadges[id] = badge;
            ApplyCardSelectionVisual(id);
        }
    }

    private void ApplyCardSelectionVisual(string id)
    {
        bool selected = _multiSelectMode && _selectedCanvasIds.Contains(id);
        var accent = (Brush)Application.Current.Resources["AccentBrush"];
        var cardBorder = (Brush)Application.Current.Resources["CardBorderBrush"];
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        if (_cardBorders.TryGetValue(id, out var border))
        {
            border.BorderBrush = selected ? accent : cardBorder;
            border.BorderThickness = new(selected ? 2 : 1);
        }
        if (_checkBadges.TryGetValue(id, out var badge))
        {
            badge.Visibility = _multiSelectMode ? Visibility.Visible : Visibility.Collapsed;
            badge.Background = selected ? accent : transparent;
            badge.BorderBrush = selected ? accent : cardBorder;
            if (badge.Child is FontIcon icon)
                icon.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateBatchUi()
    {
        MultiSelectButton.Visibility = !_multiSelectMode && _visibleDocuments.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        CreateCanvasButton.Visibility = _multiSelectMode ? Visibility.Collapsed : Visibility.Visible;
        BatchBar.Visibility = _multiSelectMode ? Visibility.Visible : Visibility.Collapsed;

        int selCount = _selectedCanvasIds.Count;
        BatchCountLabel.Text = $"已选 {selCount} 项";
        BatchDeleteButton.IsEnabled = selCount > 0;
        bool allSelected = _visibleDocuments.Count > 0 && selCount == _visibleDocuments.Count;
        SelectAllButton.Content = allSelected ? "取消全选" : "全选";

        foreach (var id in _cardBorders.Keys.ToList())
            ApplyCardSelectionVisual(id);
    }

    private void OnEnterMultiSelect(object sender, RoutedEventArgs e)
    {
        _multiSelectMode = true;
        _selectedCanvasIds.Clear();
        UpdateBatchUi();
    }

    private void OnExitMultiSelect(object sender, RoutedEventArgs e)
    {
        _multiSelectMode = false;
        _selectedCanvasIds.Clear();
        UpdateBatchUi();
    }

    private void OnSelectAllToggle(object sender, RoutedEventArgs e)
    {
        if (_selectedCanvasIds.Count == _visibleDocuments.Count)
            _selectedCanvasIds.Clear();
        else
            foreach (var doc in _visibleDocuments) _selectedCanvasIds.Add(doc.Id);
        UpdateBatchUi();
    }

    private async void OnBatchDelete(object sender, RoutedEventArgs e)
    {
        var targets = _visibleDocuments.Where(d => _selectedCanvasIds.Contains(d.Id)).ToList();
        if (targets.Count == 0) return;

        var previewLines = string.Join("\n", targets.Take(5).Select(t => $"• {t.Title}"));
        if (targets.Count > 5) previewLines += $"\n• 等共 {targets.Count} 张画布";

        var first = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = $"删除选中的 {targets.Count} 张画布？",
            Content = $"即将永久物理删除以下画布：\n{previewLines}\n\n删除后无法恢复。",
            PrimaryButtonText = "继续删除", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await first.ShowAsync() != ContentDialogResult.Primary) return;

        var second = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = "二次确认：永久删除",
            Content = $"请再次确认：彻底删除选中的 {targets.Count} 张画布？此操作不可撤销。",
            PrimaryButtonText = "确认永久删除", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await second.ShowAsync() == ContentDialogResult.Primary)
        {
            _multiSelectMode = false;
            _selectedCanvasIds.Clear();
            Refresh(() => Repository.DeleteMany(targets.Select(t => t.Id)));
        }
    }

    private void OnEmptyAction(object sender, RoutedEventArgs e) => OnCreate(sender, e);

    private async void OnCreateFolder(object sender, RoutedEventArgs e) =>
        await EditFolderAsync(null, defaultParentId: _selectedFolder is AllFolderTag or UncatFolderTag ? null : _selectedFolder);

    private async Task EditFolderAsync(CanvasFolder? folder, string? defaultParentId = null)
    {
        var box = new TextBox
        {
            Header = "文件夹名称", PlaceholderText = "如：项目架构、需求拆解", MaxLength = 40,
            Text = folder?.Name ?? ""
        };

        // 防止把目录移入自身或其子目录造成循环
        var exclude = folder is null ? null : CollectSubtreeIds(folder.Id);
        var flat = FlattenFolderTree(exclude);

        var parentBox = new ComboBox
        {
            Header = "上级目录", HorizontalAlignment = HorizontalAlignment.Stretch
        };
        parentBox.Items.Add(new ComboBoxItem { Content = "无（顶级目录）", Tag = "" });
        foreach (var (f, depth) in flat)
        {
            var prefix = depth == 0 ? "" : new string('　', depth) + "└ ";
            parentBox.Items.Add(new ComboBoxItem { Content = prefix + f.Name, Tag = f.Id });
        }

        var initialParent = folder is not null ? (folder.ParentId ?? "") : (defaultParentId ?? "");
        int idx = flat.FindIndex(x => x.Folder.Id == initialParent);
        parentBox.SelectedIndex = idx >= 0 ? idx + 1 : 0;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = folder is null ? "新建文件夹" : "修改文件夹",
            Content = new StackPanel { Spacing = 14, Children = { box, parentBox } },
            PrimaryButtonText = folder is null ? "创建" : "保存",
            CloseButtonText = "取消",
            IsPrimaryButtonEnabled = folder is not null,
            DefaultButton = ContentDialogButton.Primary
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(box.Text);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var pickedParent = (parentBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var parentId = string.IsNullOrEmpty(pickedParent) ? null : pickedParent;
        Refresh(() =>
        {
            var id = Repository.SaveFolder(folder?.Id, box.Text, parentId);
            if (parentId != null) _collapsedFolders.Remove(parentId);
            if (folder is null) _selectedFolder = id;
        });
    }

    private async Task DeleteFolderAsync(CanvasFolder folder)
    {
        var subtreeIds = CollectSubtreeIds(folder.Id);
        int subFolderCount = subtreeIds.Count - 1;
        int canvasCount = _documents.Count(d => d.FolderId != null && subtreeIds.Contains(d.FolderId));

        var first = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = "删除文件夹？",
            Content = $"即将永久物理删除文件夹“{folder.Name}”：\n• 包含子文件夹：{subFolderCount} 个\n• 包含画布：{canvasCount} 张\n\n删除后所有子文件夹与画布都将彻底清空，无法恢复。",
            PrimaryButtonText = "继续删除", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await first.ShowAsync() != ContentDialogResult.Primary) return;

        var second = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = "二次确认：永久删除",
            Content = $"请再次确认：彻底删除“{folder.Name}”及其下全部 {subFolderCount} 个子文件夹和 {canvasCount} 张画布？此操作不可撤销。",
            PrimaryButtonText = "确认永久删除", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await second.ShowAsync() == ContentDialogResult.Primary)
            Refresh(() => Repository.DeleteFolderCascade(subtreeIds));
    }

    private async void OnCreate(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CanvasDocument document })
            await EditAsync(document);
    }

    private async Task EditAsync(CanvasDocument? document)
    {
        var title = new TextBox
        {
            Header = "画布名称", PlaceholderText = "输入名称", MaxLength = 80,
            Text = document?.Title ?? ""
        };
        var flat = FlattenFolderTree();
        var folderBox = new ComboBox
        {
            Header = "所属文件夹", HorizontalAlignment = HorizontalAlignment.Stretch
        };
        folderBox.Items.Add(new ComboBoxItem { Content = "未分类", Tag = "" });
        foreach (var (f, depth) in flat)
        {
            var prefix = depth == 0 ? "" : new string('　', depth) + "└ ";
            folderBox.Items.Add(new ComboBoxItem { Content = prefix + f.Name, Tag = f.Id });
        }

        var defaultFolderId = document is not null
            ? (document.FolderId ?? "")
            : (_selectedFolder is AllFolderTag or UncatFolderTag ? "" : _selectedFolder);
        int fIdx = flat.FindIndex(x => x.Folder.Id == defaultFolderId);
        folderBox.SelectedIndex = fIdx >= 0 ? fIdx + 1 : 0;

        var description = new TextBox
        {
            Header = "描述（可选）", PlaceholderText = "记录画布的用途或想法", MaxLength = 500,
            Text = document?.Description ?? "", AcceptsReturn = true, Height = 120,
            TextWrapping = TextWrapping.Wrap
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = document is null ? "新建画布" : "修改画布",
            Content = new StackPanel { Spacing = 14, Children = { title, folderBox, description } },
            PrimaryButtonText = document is null ? "创建" : "保存",
            CloseButtonText = "取消", IsPrimaryButtonEnabled = document is not null,
            DefaultButton = ContentDialogButton.Primary
        };
        title.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(title.Text);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var pickedFolder = (folderBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var targetFolderId = string.IsNullOrEmpty(pickedFolder) ? null : pickedFolder;
        Refresh(() => Repository.Save(document?.Id, title.Text, description.Text, targetFolderId));
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CanvasDocument document }) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = "删除画布？", Content = $"确定删除“{document.Title}”吗？删除后无法恢复。",
            PrimaryButtonText = "删除", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            Refresh(() => Repository.Delete(document.Id));
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CanvasDocument document }) return;
        if (_multiSelectMode)
        {
            if (!_selectedCanvasIds.Add(document.Id))
                _selectedCanvasIds.Remove(document.Id);
            UpdateBatchUi();
            return;
        }
        try
        {
            EditorHost.Content = new CanvasEditor(Repository, document, OnBack);
            Library.Visibility = Visibility.Collapsed;
            EditorHost.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void OnBack()
    {
        EditorHost.Visibility = Visibility.Collapsed;
        EditorHost.Content = null;
        Library.Visibility = Visibility.Visible;
        Refresh();
    }
}
