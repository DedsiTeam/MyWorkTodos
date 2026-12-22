using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace MyWorkTodos;

public sealed partial class CanvasEditor : UserControl
{
    private readonly CanvasRepository _repository;
    private readonly string _id;
    private readonly Action _back;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private CanvasView _view;
    private Dictionary<string, CanvasElement> _items;
    private Dictionary<string, CanvasElement> _saved;
    private readonly HashSet<string> _selected = [];
    private readonly List<Dictionary<string, CanvasElement>> _undo = [];
    private readonly Stack<Dictionary<string, CanvasElement>> _redo = new();
    private List<CanvasElement> _clipboard = [];
    private bool _dirty;
    private bool _editing;
    private string _tool = "Select";
    private string? _source;

    private UIElement? _keyHost;

    internal CanvasEditor(CanvasRepository repository, CanvasDocument document, Action back)
    {
        _repository = repository;
        _id = document.Id;
        _back = back;
        var content = repository.LoadContent(_id);
        _view = content.View;
        _saved = _items = content.Items.ToDictionary(i => i.Id);
        InitializeComponent();
        InitStyleControls();
        InitShapeDrawer();
        InitContainerMenu();
        InitDddMenu();
        TitleLabel.Text = document.Title;
        ToolTipService.SetToolTip(TitleLabel, document.Description.Length > 0 ? document.Description : document.Title);
        _timer.Tick += (_, _) => Save();
        _flowTimer.Tick += (_, _) =>
        {
            if (!IsEffectivelyVisible()) return;
            _flowOffset = (_flowOffset - 0.24 + 12) % 12;
            _cometPhase = (_cometPhase + 0.011) % 1.0;
            foreach (var line in _animatedLines)
                line.StrokeDashOffset = _flowOffset;
            UpdateCometPositions();
        };
        Loaded += (_, _) =>
        {
            AttachKeyHost();
            Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged += OnClipboardChanged;
            SetTool("Select");
            Focus(FocusState.Programmatic);
        };
        LostFocus += (_, _) => SetSpaceHeld(false);
        Unloaded += (_, _) =>
        {
            _flowTimer.Stop();
            Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged -= OnClipboardChanged;
            DetachKeyHost();
            CancelGesture();
            Save();
        };
    }

    private void OnClipboardChanged(object? sender, object e) => _preferSystemClipboard = true;

    private void AttachKeyHost()
    {
        if (_keyHost != null || XamlRoot?.Content is not UIElement host) return;
        _keyHost = host;
        _keyHost.PreviewKeyDown += OnHostPreviewKeyDown;
        _keyHost.PreviewKeyUp += OnHostPreviewKeyUp;
    }

    private void DetachKeyHost()
    {
        if (_keyHost == null) return;
        _keyHost.PreviewKeyDown -= OnHostPreviewKeyDown;
        _keyHost.PreviewKeyUp -= OnHostPreviewKeyUp;
        _keyHost = null;
    }

    private bool IsEffectivelyVisible()
    {
        if (!IsLoaded || ActualWidth <= 0 || ActualHeight <= 0) return false;
        DependencyObject? cur = this;
        while (cur != null)
        {
            if (cur is UIElement el && el.Visibility != Visibility.Visible) return false;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return true;
    }

    private bool IsTextInputFocused() =>
        XamlRoot != null && FocusManager.GetFocusedElement(XamlRoot) is TextBox or RichEditBox or PasswordBox or NumberBox;

    private void OnHostPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsEffectivelyVisible() || IsTextInputFocused()) return;
        OnEditorKey(sender, e);
    }

    private void OnHostPreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!IsEffectivelyVisible()) return;
        OnEditorKeyUp(sender, e);
    }

    private void Dirty()
    {
        _dirty = true;
        Status.Text = "待保存";
        _timer.Stop();
        _timer.Start();
    }

    private bool Save()
    {
        _timer.Stop();
        if (!_dirty) return true;
        try
        {
            // 拖动中的布局仅供预览，不写入半完成的操作。
            var view = _pointer != null && _gesture == Gesture.Pan ? _initial : _view;
            _repository.SaveContent(_id, view, _saved, _beforeDrag ?? _items);
            _saved = _beforeDrag ?? _items;
            _dirty = false;
            Status.Text = "已保存";
            ErrorBar.IsOpen = false;
            return true;
        }
        catch (Exception ex)
        {
            Status.Text = "未保存";
            ErrorBar.Title = "保存失败";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            return false;
        }
    }

    private void Retry(object sender, RoutedEventArgs e) => Save();

    private async void ManualSave()
    {
        if (!Save()) return;
        Status.Text = "已保存 ✓";
        Status.Foreground = _accent;
        await Task.Delay(1500);
        if (IsLoaded && Status.Text == "已保存 ✓")
        {
            Status.Text = _dirty ? "待保存" : "已保存";
            Status.Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"];
        }
    }

    private void Back(object sender, RoutedEventArgs e)
    {
        if (_pointer == null && Save()) _back();
    }

    // 每次操作只复制索引，未改变的不可变元素由历史记录共享。
    private void Commit(Dictionary<string, CanvasElement> next)
    {
        _undo.Add(_items);
        if (_undo.Count > 80) _undo.RemoveAt(0);
        _redo.Clear();
        _items = next;
        Changed();
    }

    private void Changed()
    {
        _selected.RemoveWhere(id => !_items.ContainsKey(id));
        _source = null;
        Dirty();
        Render();
        if (TodoDrawer.Visibility == Visibility.Visible) RebuildTodoDrawerList();
    }

    private void DeleteSelected()
    {
        var removable = _selected
            .Where(id => _items.TryGetValue(id, out var el) && !el.Locked)
            .ToHashSet();
        if (removable.Count == 0) return;
        Commit(_items.Values.Where(i => !removable.Contains(i.Id) &&
            !(i.From is string from && removable.Contains(from)) &&
            !(i.To is string to && removable.Contains(to))).ToDictionary(i => i.Id));
    }

    private void Copy()
    {
        _clipboard = _items.Values.Where(i => i.Kind != ElementKind.Arrow && _selected.Contains(i.Id)
            || i.From is string from && i.To is string to && _selected.Contains(from) && _selected.Contains(to)).ToList();
        if (_clipboard.Count > 0) _preferSystemClipboard = false;
    }

    private void CloneIntoCanvas(List<CanvasElement> source, double dx, double dy)
    {
        var ids = source.ToDictionary(i => i.Id, _ => Ulid.NewUlid().ToString());
        var next = new Dictionary<string, CanvasElement>(_items);
        var groupMap = new Dictionary<string, string>();
        string? MapGroup(string? gid)
        {
            if (string.IsNullOrEmpty(gid)) return null;
            if (!groupMap.TryGetValue(gid, out var ng))
                groupMap[gid] = ng = Ulid.NewUlid().ToString();
            return ng;
        }
        _selected.Clear();
        var nextZ = NextZIndex();
        foreach (var item in source)
        {
            var copy = item with
            {
                Id = ids[item.Id], X = item.X + dx, Y = item.Y + dy,
                From = item.From is null ? null : ids[item.From],
                To = item.To is null ? null : ids[item.To],
                ZIndex = item.Kind == ElementKind.Arrow ? 0 : nextZ++,
                GroupId = MapGroup(item.GroupId),
                Locked = false
            };
            next.Add(copy.Id, copy);
            _selected.Add(copy.Id);
        }
        Commit(next);
    }

    private void Paste(Windows.Foundation.Point? atWorld = null)
    {
        if (_clipboard.Count == 0) return;
        var filtered = _clipboard.Where(i =>
            i.Kind != ElementKind.Todo || string.IsNullOrEmpty(i.TodoId) || FindTodoOnCanvas(i.TodoId) == null).ToList();
        var allowedIds = filtered.Select(i => i.Id).ToHashSet();
        filtered = filtered.Where(i =>
            i.Kind != ElementKind.Arrow || (i.From != null && i.To != null && allowedIds.Contains(i.From) && allowedIds.Contains(i.To))).ToList();
        if (filtered.Count == 0) return;
        double dx, dy;
        if (atWorld is { } target && filtered.Any(i => i.Kind != ElementKind.Arrow))
        {
            var nodes = filtered.Where(i => i.Kind != ElementKind.Arrow).ToArray();
            double cx = (nodes.Min(n => n.X) + nodes.Max(n => n.X + n.Width)) / 2;
            double cy = (nodes.Min(n => n.Y) + nodes.Max(n => n.Y + n.Height)) / 2;
            dx = target.X - cx;
            dy = target.Y - cy;
        }
        else
        {
            dx = dy = 24 / _view.Zoom;
        }
        CloneIntoCanvas(filtered, dx, dy);
        if (atWorld is null) Copy();
    }

    private void Duplicate()
    {
        var source = _items.Values.Where(i =>
            (i.Kind != ElementKind.Arrow && i.Kind != ElementKind.Todo && _selected.Contains(i.Id))
            || (i.From is string from && i.To is string to && _selected.Contains(from) && _selected.Contains(to)
                && _items[from].Kind != ElementKind.Todo && _items[to].Kind != ElementKind.Todo)).ToList();
        if (source.Count == 0) return;
        var offset = 24 / _view.Zoom;
        CloneIntoCanvas(source, offset, offset);
    }

    private CanvasElement? SingleItem => _selected.Count == 1 &&
        _items.TryGetValue(_selected.First(), out var item) ? item : null;

    private CanvasElement? SingleNode => SingleItem is { Kind: not ElementKind.Arrow } item ? item : null;

    private CanvasElement? SingleEditable => SingleItem is { Kind: not ElementKind.Image, Locked: false } item ? item : null;

    private async Task EditAsync(CanvasElement item, bool creating = false)
    {
        if (_editing || item.Kind == ElementKind.Image || item.Locked) return;
        if (item.Kind == ElementKind.Ddd)
        {
            await EditDddAsync(item);
            return;
        }
        _editing = true;
        try
        {
            var isArrow = item.Kind == ElementKind.Arrow;
            var isTodo = item.Kind == ElementKind.Todo;
            var isContainer = item.Kind == ElementKind.Container;
            var isDdd = item.Kind == ElementKind.Ddd;
            var titleBox = isTodo ? new TextBox
            {
                Header = "待办标题", Text = item.TodoTitle ?? "", PlaceholderText = "输入标题", MaxLength = 200
            } : null;
            var text = new TextBox
            {
                Header = isTodo ? "待办内容" : (isDdd ? "第一行为名称，后续行为属性/方法（可用 --- 分隔）" : null),
                Text = item.Text,
                PlaceholderText = isArrow ? "输入连线标签文字（留空可清除）"
                    : isContainer ? "输入容器标题"
                    : isDdd ? "名称\n+ 属性: 类型\n---\n+ 方法()"
                    : "输入内容（可在选中后于悬浮工具栏调整样式）",
                AcceptsReturn = !isArrow && !isContainer, TextWrapping = TextWrapping.Wrap,
                Height = (isArrow || isContainer) ? 72 : (isTodo ? 130 : 170),
                MaxLength = (isArrow || isContainer) ? 120 : 4000
            };
            object content = isTodo
                ? new StackPanel { Spacing = 12, Children = { titleBox!, text } }
                : text;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                Title = item.Kind switch
                {
                    ElementKind.Note => "便签",
                    ElementKind.Text => "文字",
                    ElementKind.Arrow => "连线标签",
                    ElementKind.Todo => "待办卡片",
                    ElementKind.Container => "容器标题",
                    ElementKind.Ddd => $"编辑{ResolveDdd(item).Label}",
                    _ => CanvasShapes.Resolve(item).Name
                },
                Content = content,
                PrimaryButtonText = creating ? "添加" : "保存", CloseButtonText = "取消"
            };
            void Validate() => dialog.IsPrimaryButtonEnabled =
                item.Kind != ElementKind.Text || !string.IsNullOrWhiteSpace(text.Text);
            text.TextChanged += (_, _) => Validate();
            Validate();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var updated = isTodo
                ? item with { TodoTitle = titleBox!.Text.Trim(), Text = text.Text.Trim() }
                : item with { Text = text.Text.Trim() };
            if (!creating && updated == item) return;
            _selected.Clear();
            _selected.Add(item.Id);
            Commit(new(_items) { [item.Id] = updated });
        }
        finally
        {
            _editing = false;
            Focus(FocusState.Programmatic);
        }
    }

    private void ToolClick(object sender, RoutedEventArgs e)
    {
        SetTool((string)((Button)sender).Tag);
        Focus(FocusState.Programmatic);
    }

    private void SetTool(string tool)
    {
        _tool = tool;
        _source = null;
        UpdateToolAppearance();
    }

    private void UpdateToolAppearance()
    {
        ProtectedCursor = ActiveTool == "Pan" ? _hand : _arrow;
        foreach (Button button in Tools.Children)
        {
            var tag = (string)button.Tag;
            bool active = tag == ActiveTool ||
                (tag == "Shapes" && (ShapeDrawer.Visibility == Visibility.Visible || ActiveTool == "Shape")) ||
                (tag == "Todos" && TodoDrawer.Visibility == Visibility.Visible);
            var fg = (Brush)Application.Current.Resources[active ? "AccentBrush" : "InkPrimaryBrush"];
            button.Background = (Brush)Application.Current.Resources[active ? "AccentSoftBrush" : "SurfaceBrush"];
            button.Foreground = fg;
            if (button.Content is Microsoft.UI.Xaml.Shapes.Shape shape) shape.Stroke = fg;
        }
        UpdateShapeDrawerHighlight();
        Render();
    }

    private void CommandClick(object sender, RoutedEventArgs e)
    {
        Focus(FocusState.Programmatic);
        Command((string)((Button)sender).Tag);
    }

    private void Command(string command)
    {
        if (_editing || _pointer != null) return;
        switch (command)
        {
            case "Undo" when _undo.Count > 0:
                _redo.Push(_items);
                _items = _undo[^1];
                _undo.RemoveAt(_undo.Count - 1);
                Changed();
                break;
            case "Redo" when _redo.Count > 0:
                _undo.Add(_items);
                _items = _redo.Pop();
                Changed();
                break;
            case "Delete": DeleteSelected(); break;
            case "Edit" when SingleEditable is { } single: _ = EditAsync(single); break;
            case "Copy": Copy(); break;
            case "Paste": PasteCommandAsync(); break;
            case "Duplicate": Duplicate(); break;
            case "CopyStyle": CopyStyle(); break;
            case "PasteStyle": PasteStyle(); break;
            case "Group": GroupSelected(); break;
            case "Ungroup": UngroupSelected(); break;
            case "ToggleLock": ToggleLockSelected(); break;
            case "All": _selected.UnionWith(_items.Keys); Render(); break;
            case "Save": ManualSave(); break;
            case "Fit": Fit(); break;
            case "Plus": case "Minus": case "Reset":
                ZoomAt(Center, command == "Reset" ? 1 : _view.Zoom * (command == "Plus" ? 1.2 : 1 / 1.2));
                break;
        }
    }

    private void OnEditorKey(object sender, KeyRoutedEventArgs e)
    {
        if (_editing || SpacingFlyout.IsOpen || HasOpenStyleFlyout || LayerFlyout.IsOpen || ContainerFlyout.IsOpen) return;
        if (e.Key == VirtualKey.Space)
        {
            SetSpaceHeld(true);
            e.Handled = true;
            return;
        }
        if (e.Key == VirtualKey.Escape)
        {
            CancelGesture();
            _selected.Clear();
            SetTool("Select");
            e.Handled = true;
            return;
        }
        if (_pointer != null) return;
        if (Down(VirtualKey.Control))
        {
            if ((int)e.Key == 221) // ']'
            {
                ReorderLayer(Down(VirtualKey.Shift) ? "Front" : "Forward");
                e.Handled = true;
                return;
            }
            if ((int)e.Key == 219) // '['
            {
                ReorderLayer(Down(VirtualKey.Shift) ? "Back" : "Backward");
                e.Handled = true;
                return;
            }
            var action = e.Key switch
            {
                VirtualKey.Z => Down(VirtualKey.Shift) ? "Redo" : "Undo",
                VirtualKey.Y => "Redo", VirtualKey.A => "All", VirtualKey.S => "Save",
                VirtualKey.C => Down(VirtualKey.Shift) ? "CopyStyle" : "Copy",
                VirtualKey.V => Down(VirtualKey.Shift) ? "PasteStyle" : "Paste",
                VirtualKey.D => "Duplicate",
                VirtualKey.G => Down(VirtualKey.Shift) ? "Ungroup" : "Group",
                VirtualKey.L => "ToggleLock",
                _ => null
            };
            if (action is null) return;
            Command(action);
        }
        else switch (e.Key)
        {
            case VirtualKey.V: SetTool("Select"); break;
            case VirtualKey.H: SetTool("Pan"); break;
            case VirtualKey.R: SelectShape("rounded_rect"); break;
            case VirtualKey.O: SelectShape("ellipse"); break;
            case VirtualKey.D: SelectShape("diamond"); break;
            case VirtualKey.T: SetTool("Text"); break;
            case VirtualKey.N: SetTool("Note"); break;
            case VirtualKey.Delete:
            case VirtualKey.Back: Command("Delete"); break;
            case VirtualKey.F2: Command("Edit"); break;
            case VirtualKey.F: Command("Fit"); break;
            default: return;
        }
        e.Handled = true;
    }
}
