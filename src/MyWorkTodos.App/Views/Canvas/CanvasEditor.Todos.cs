using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private TodoRepository? _todoRepo;
    private List<TodoItem> _drawerTodos = [];
    private string _todoDrawerFilter = "all";
    private uint? _todoDragPointer;
    private TodoItem? _todoDragItem;
    private string? _todoDragId;
    private Point _todoDragStart;
    private bool _todoDragMoved;
    private Dictionary<string, CanvasElement>? _todoBeforeDrag;

    private bool HasActiveDrawerDrag => _libDragPointer != null || _todoDragPointer != null;

    private CanvasElement? FindTodoOnCanvas(string todoId) =>
        _items.Values.FirstOrDefault(i => i.Kind == ElementKind.Todo && i.TodoId == todoId);

    private void ToggleTodoDrawerClick(object sender, RoutedEventArgs e)
    {
        bool opening = TodoDrawer.Visibility != Visibility.Visible;
        if (opening)
        {
            ShapeDrawer.Visibility = Visibility.Collapsed;
            TodoDrawer.Visibility = Visibility.Visible;
            LoadDrawerTodos();
        }
        else
        {
            TodoDrawer.Visibility = Visibility.Collapsed;
        }
        UpdateToolAppearance();
        Focus(FocusState.Programmatic);
    }

    private void CloseTodoDrawerClick(object sender, RoutedEventArgs e)
    {
        TodoDrawer.Visibility = Visibility.Collapsed;
        UpdateToolAppearance();
        Focus(FocusState.Programmatic);
    }

    private void RefreshTodosClick(object sender, RoutedEventArgs e)
    {
        LoadDrawerTodos();
        Focus(FocusState.Programmatic);
    }

    private void TodoFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _todoDrawerFilter = tag;
        RebuildTodoDrawerList();
        Focus(FocusState.Programmatic);
    }

    private void LoadDrawerTodos()
    {
        try
        {
            _todoRepo ??= new TodoRepository();
            _drawerTodos = _todoRepo.GetAll()
                .OrderBy(t => t.Status)
                .ThenByDescending(t => t.CreatedAt)
                .ToList();
        }
        catch
        {
            _drawerTodos = [];
        }
        RebuildTodoDrawerList();
    }

    private static (string Label, string AccentHex, string SoftHex) StatusMeta(TodoStatus status) => status switch
    {
        TodoStatus.InProgress => ("进行中", "#2262C6", "#EDF4FF"),
        TodoStatus.Done => ("已完成", "#197A54", "#EAF8F1"),
        _ => ("待处理", "#7B5FE7", "#F2EFFD")
    };

    private static (string AccentHex, string SoftHex, string DotGlyph) TodoStatusColors(string? label) => label switch
    {
        "进行中" => ("#2262C6", "#EDF4FF", "●"),
        "已完成" => ("#197A54", "#EAF8F1", "✓"),
        _ => ("#7B5FE7", "#F2EFFD", "●")
    };

    private static (string TextHex, string BgHex) TodoPriorityColors(string? label) => label switch
    {
        "高" => ("#C83E32", "#FDECEC"),
        "低" => ("#5A6075", "#F1F2F6"),
        _ => ("#5A6075", "#F1F1F5")
    };

    private void RebuildTodoDrawerList()
    {
        foreach (Button btn in TodoFilterBar.Children)
        {
            bool active = (string)btn.Tag == _todoDrawerFilter;
            btn.Background = (Brush)Application.Current.Resources[active ? "AccentSoftBrush" : "SurfaceBrush"];
            btn.Foreground = (Brush)Application.Current.Resources[active ? "AccentBrush" : "InkSecondaryBrush"];
        }

        TodoDrawerList.Children.Clear();
        IEnumerable<TodoItem> query = _todoDrawerFilter switch
        {
            "pending" => _drawerTodos.Where(t => t.Status == TodoStatus.Pending),
            "in_progress" => _drawerTodos.Where(t => t.Status == TodoStatus.InProgress),
            "done" => _drawerTodos.Where(t => t.Status == TodoStatus.Done),
            _ => _drawerTodos
        };
        var items = query.ToList();
        if (items.Count == 0)
        {
            TodoDrawerList.Children.Add(new TextBlock
            {
                Text = "暂无符合条件的待办事项",
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"],
                Margin = new(4, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        foreach (var todo in items)
        {
            var existingOnCanvas = FindTodoOnCanvas(todo.Id);
            bool alreadyPlaced = existingOnCanvas != null;
            var (statusLabel, accentHex, softHex) = StatusMeta(todo.Status);
            var priorityLabel = todo.Priority switch { Priority.High => "高", Priority.Low => "低", _ => "普通" };

            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            header.Children.Add(new Border
            {
                Background = CachedBrush(softHex),
                CornerRadius = new(5),
                Padding = new(6, 1, 6, 2),
                Child = new TextBlock { Text = statusLabel, FontSize = 11, Foreground = CachedBrush(accentHex), FontWeight = FontWeights.SemiBold }
            });
            header.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["SubtleSurfaceBrush"],
                CornerRadius = new(5),
                Padding = new(6, 1, 6, 2),
                Child = new TextBlock { Text = priorityLabel, FontSize = 11, Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"] }
            });
            if (alreadyPlaced)
            {
                header.Children.Add(new Border
                {
                    Background = CachedBrush("#F2EFFD"),
                    CornerRadius = new(5),
                    Padding = new(6, 1, 6, 2),
                    Child = new TextBlock { Text = "已在画布", FontSize = 11, Foreground = CachedBrush("#7B5FE7"), FontWeight = FontWeights.SemiBold }
                });
            }

            var body = new StackPanel { Spacing = 5 };
            body.Children.Add(header);
            body.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(todo.Title) ? "（无标题待办）" : todo.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(todo.Preview))
            {
                body.Children.Add(new TextBlock
                {
                    Text = todo.Preview,
                    FontSize = 12,
                    Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"],
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            var card = new Border
            {
                Background = CachedBrush("#FFFFFF"),
                BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"],
                BorderThickness = new(1),
                CornerRadius = new(10),
                Padding = new(10, 8, 10, 9),
                Opacity = alreadyPlaced ? 0.62 : 1.0,
                Child = body
            };
            if (alreadyPlaced)
            {
                ToolTipService.SetToolTip(card, "该待办已在画布中（点击定位）");
                card.PointerEntered += (_, _) => card.BorderBrush = _accent;
                card.PointerExited += (_, _) => card.BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"];
                card.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(Surface).Properties.IsLeftButtonPressed) return;
                    if (FindTodoOnCanvas(todo.Id) is { } target) FocusOnElement(target);
                    e.Handled = true;
                };
            }
            else
            {
                ToolTipService.SetToolTip(card, "按住左键拖拽到画布中展示");
                card.PointerEntered += (_, _) => card.BorderBrush = _accent;
                card.PointerExited += (_, _) => card.BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"];
                card.PointerPressed += (s, e) => OnTodoDragPress((Border)s, todo, e);
                card.PointerMoved += (s, e) => OnTodoDragMove((Border)s, e);
                card.PointerReleased += (s, e) => OnTodoDragRelease((Border)s, e);
                card.PointerCaptureLost += (s, e) => OnTodoDragCancel((Border)s, e);
                card.PointerCanceled += (s, e) => OnTodoDragCancel((Border)s, e);
            }
            TodoDrawerList.Children.Add(card);
        }
    }

    private void FocusOnElement(CanvasElement element)
    {
        _selected.Clear();
        _selected.Add(element.Id);
        double cx = element.X + element.Width / 2;
        double cy = element.Y + element.Height / 2;
        _view = new(Center.X - cx * _view.Zoom, Center.Y - cy * _view.Zoom, _view.Zoom);
        Render();
        Dirty();
        Focus(FocusState.Programmatic);
    }

    private CanvasElement CreateTodoSnapshotElement(string id, TodoItem todo, Point worldCenter)
    {
        var (statusLabel, _, _) = StatusMeta(todo.Status);
        var priorityLabel = todo.Priority switch { Priority.High => "高", Priority.Low => "低", _ => "普通" };
        var title = string.IsNullOrWhiteSpace(todo.Title) ? "（无标题待办）" : todo.Title.Trim();
        var content = todo.ContentText?.Trim() ?? "";
        if (content.Length > 320) content = content[..320] + "…";

        double w = 310;
        double h = string.IsNullOrEmpty(content) ? 112 : 186;
        return new CanvasElement(
            id, ElementKind.Todo,
            worldCenter.X - w / 2d, worldCenter.Y - h / 2d, w, h,
            content, 5,
            FillHex: "#FFFFFF",
            BorderHex: "#E4E6F0",
            TextHex: "#52525B",
            FontSize: 13,
            ZIndex: NextZIndex(),
            TodoTitle: title,
            TodoStatusLabel: statusLabel,
            TodoPriorityLabel: priorityLabel,
            TodoId: todo.Id);
    }

    private sealed record TodoCardParts(
        Border Outer, Border AccentStrip, Border StatusPill, TextBlock StatusText,
        Border PriorityPill, TextBlock PriorityText, TextBlock TitleBlock,
        Border Divider, TextBlock BodyBlock);

    private Grid CreateTodoCardVisual()
    {
        var accentStrip = new Border { CornerRadius = new(11, 0, 0, 11) };

        var statusText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
        var statusPill = new Border { CornerRadius = new(6), Padding = new(7, 2, 7, 2), Child = statusText };

        var priorityText = new TextBlock { FontSize = 11, FontWeight = FontWeights.Medium };
        var priorityPill = new Border { CornerRadius = new(6), Padding = new(7, 2, 7, 2), Child = priorityText };

        var badges = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { statusPill, priorityPill }
        };

        var titleBlock = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var divider = new Border { Height = 1, Background = CachedBrush("#EFEFF5"), Margin = new(0, 2, 0, 1) };

        var bodyBlock = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var contentGrid = new Grid { Padding = new(14, 11, 14, 11), RowSpacing = 6 };
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(badges, 0);
        Grid.SetRow(titleBlock, 1);
        Grid.SetRow(divider, 2);
        Grid.SetRow(bodyBlock, 3);
        contentGrid.Children.Add(badges);
        contentGrid.Children.Add(titleBlock);
        contentGrid.Children.Add(divider);
        contentGrid.Children.Add(bodyBlock);

        var inner = new Grid();
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(accentStrip, 0);
        Grid.SetColumn(contentGrid, 1);
        inner.Children.Add(accentStrip);
        inner.Children.Add(contentGrid);

        var outer = new Border { CornerRadius = new(12), Child = inner };
        return new Grid
        {
            Children = { outer },
            Tag = new TodoCardParts(outer, accentStrip, statusPill, statusText, priorityPill, priorityText, titleBlock, divider, bodyBlock)
        };
    }

    private void UpdateTodoCardVisual(Grid container, CanvasElement item, SolidColorBrush borderBrush, double strokeThickness)
    {
        if (container.Tag is not TodoCardParts p) return;
        var (outer, accentStrip, statusPill, statusText, priorityPill, priorityText, titleBlock, divider, bodyBlock) = p;

        var statusLabel = string.IsNullOrWhiteSpace(item.TodoStatusLabel) ? "待处理" : item.TodoStatusLabel;
        var priorityLabel = string.IsNullOrWhiteSpace(item.TodoPriorityLabel) ? "普通" : item.TodoPriorityLabel;
        var (accentHex, softHex, dot) = TodoStatusColors(statusLabel);
        var (prioFg, prioBg) = TodoPriorityColors(priorityLabel);

        outer.Background = EffectiveFillBrush(item);
        outer.BorderBrush = borderBrush;
        outer.BorderThickness = new(strokeThickness);

        accentStrip.Background = CachedBrush(accentHex);

        statusPill.Background = CachedBrush(softHex);
        statusText.Text = $"{dot} {statusLabel}";
        statusText.Foreground = CachedBrush(accentHex);

        priorityPill.Background = CachedBrush(prioBg);
        priorityText.Text = priorityLabel;
        priorityText.Foreground = CachedBrush(prioFg);

        var fontFamily = EffectiveFontFamily(item);
        var baseSize = EffectiveFontSize(item);
        titleBlock.Text = string.IsNullOrWhiteSpace(item.TodoTitle) ? "（无标题待办）" : item.TodoTitle;
        titleBlock.FontFamily = fontFamily;
        titleBlock.FontSize = Math.Max(13, baseSize + 2);
        titleBlock.Foreground = CachedBrush("#18181B");
        titleBlock.TextAlignment = EffectiveTextAlign(item);

        bool hasBody = !string.IsNullOrWhiteSpace(item.Text);
        divider.Visibility = bodyBlock.Visibility = hasBody ? Visibility.Visible : Visibility.Collapsed;
        if (hasBody)
        {
            bodyBlock.Text = item.Text;
            bodyBlock.FontFamily = fontFamily;
            bodyBlock.FontSize = baseSize;
            bodyBlock.FontWeight = item.Bold ? FontWeights.Bold : FontWeights.Normal;
            bodyBlock.Foreground = EffectiveTextBrush(item);
            bodyBlock.TextAlignment = EffectiveTextAlign(item);
            bodyBlock.LineHeight = baseSize * 1.5;
        }
    }

    private void OnTodoDragPress(Border card, TodoItem todo, PointerRoutedEventArgs e)
    {
        if (_editing || _pointer != null || HasActiveDrawerDrag || FindTodoOnCanvas(todo.Id) != null) return;
        var pt = e.GetCurrentPoint(Surface);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (!card.CapturePointer(e.Pointer)) return;
        _todoDragPointer = e.Pointer.PointerId;
        _todoDragItem = todo;
        _todoDragId = Ulid.NewUlid().ToString();
        _todoDragStart = pt.Position;
        _todoDragMoved = false;
        _todoBeforeDrag = _items;
        e.Handled = true;
    }

    private void OnTodoDragMove(Border card, PointerRoutedEventArgs e)
    {
        if (_todoDragPointer != e.Pointer.PointerId || _todoDragItem == null || _todoDragId == null || _todoBeforeDrag == null) return;
        var pos = e.GetCurrentPoint(Surface).Position;
        if (!_todoDragMoved && Math.Abs(pos.X - _todoDragStart.X) + Math.Abs(pos.Y - _todoDragStart.Y) < 6) return;
        _todoDragMoved = true;

        double drawerRight = TodoDrawer.Visibility == Visibility.Visible ? TodoDrawer.ActualWidth + 14 : 0;
        if (pos.X > drawerRight)
        {
            if (ReferenceEquals(_items, _todoBeforeDrag)) _items = new(_todoBeforeDrag);
            _items[_todoDragId] = CreateTodoSnapshotElement(_todoDragId, _todoDragItem, World(pos));
            _selected.Clear();
            _selected.Add(_todoDragId);
            Render();
        }
        else if (!ReferenceEquals(_items, _todoBeforeDrag))
        {
            _items = _todoBeforeDrag;
            _selected.Clear();
            Render();
        }
        e.Handled = true;
    }

    private void OnTodoDragRelease(Border card, PointerRoutedEventArgs e)
    {
        if (_todoDragPointer != e.Pointer.PointerId) return;
        var moved = _todoDragMoved;
        var id = _todoDragId;
        var before = _todoBeforeDrag;
        _todoDragPointer = null;
        _todoDragItem = null;
        _todoDragId = null;
        _todoBeforeDrag = null;
        _todoDragMoved = false;
        card.ReleasePointerCapture(e.Pointer);
        e.Handled = true;

        if (!moved) return;
        if (id != null && before != null && !ReferenceEquals(_items, before) && _items.ContainsKey(id))
        {
            var next = _items;
            _items = before;
            _selected.Clear();
            _selected.Add(id);
            Commit(next);
            SetTool("Select");
        }
        else if (before != null)
        {
            _items = before;
            Render();
        }
        Focus(FocusState.Programmatic);
    }

    private void OnTodoDragCancel(Border card, PointerRoutedEventArgs e)
    {
        if (_todoDragPointer != e.Pointer.PointerId) return;
        var before = _todoBeforeDrag;
        _todoDragPointer = null;
        _todoDragItem = null;
        _todoDragId = null;
        _todoBeforeDrag = null;
        _todoDragMoved = false;
        card.ReleasePointerCapture(e.Pointer);
        if (before != null)
        {
            _items = before;
            _selected.Clear();
            Render();
        }
    }
}
