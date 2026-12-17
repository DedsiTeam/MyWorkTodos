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

    internal CanvasEditor(CanvasRepository repository, CanvasDocument document, Action back)
    {
        _repository = repository;
        _id = document.Id;
        _back = back;
        var content = repository.LoadContent(_id);
        _view = content.View;
        _saved = _items = content.Items.ToDictionary(i => i.Id);
        InitializeComponent();
        TitleLabel.Text = document.Title;
        ToolTipService.SetToolTip(TitleLabel, document.Description.Length > 0 ? document.Description : document.Title);
        _timer.Tick += (_, _) => Save();
        Loaded += (_, _) => { SetTool("Select"); Focus(FocusState.Programmatic); };
        LostFocus += (_, _) => SetSpaceHeld(false);
        Unloaded += (_, _) =>
        {
            CancelGesture();
            Save();
        };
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
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            return false;
        }
    }

    private void Retry(object sender, RoutedEventArgs e) => Save();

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
    }

    private void DeleteSelected()
    {
        if (_selected.Count == 0) return;
        Commit(_items.Values.Where(i => !_selected.Contains(i.Id) &&
            !(i.From is string from && _selected.Contains(from)) &&
            !(i.To is string to && _selected.Contains(to))).ToDictionary(i => i.Id));
    }

    private void Copy()
    {
        _clipboard = _items.Values.Where(i => i.Kind != ElementKind.Arrow && _selected.Contains(i.Id)
            || i.From is string from && i.To is string to && _selected.Contains(from) && _selected.Contains(to)).ToList();
    }

    private void Paste()
    {
        if (_clipboard.Count == 0) return;
        var ids = _clipboard.ToDictionary(i => i.Id, _ => Ulid.NewUlid().ToString());
        var next = new Dictionary<string, CanvasElement>(_items);
        _selected.Clear();
        var offset = 24 / _view.Zoom;
        foreach (var item in _clipboard)
        {
            var copy = item with
            {
                Id = ids[item.Id], X = item.X + offset, Y = item.Y + offset,
                From = item.From is null ? null : ids[item.From],
                To = item.To is null ? null : ids[item.To]
            };
            next.Add(copy.Id, copy);
            _selected.Add(copy.Id);
        }
        Commit(next);
        Copy();
    }

    private CanvasElement? SingleNode => _selected.Count == 1 &&
        _items.TryGetValue(_selected.First(), out var item) && item.Kind != ElementKind.Arrow ? item : null;

    private async Task EditAsync(CanvasElement item, bool creating = false)
    {
        if (_editing) return;
        _editing = true;
        try
        {
            var text = new TextBox
            {
                Text = item.Text, PlaceholderText = "输入内容", AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, Height = 170, MaxLength = 4000
            };
            var colors = new ComboBox { Header = "颜色", HorizontalAlignment = HorizontalAlignment.Stretch };
            string[] names = ["金黄", "薄荷", "天蓝", "薰衣草", "珊瑚", "灰白"];
            for (int i = 0; i < names.Length; i++)
                colors.Items.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 10,
                    Children = { new Border { Width = 20, Height = 20, CornerRadius = new(5), Background = Palette[i] },
                        new TextBlock { Text = names[i] } }
                });
            colors.SelectedIndex = item.Color;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                Title = item.Kind switch { ElementKind.Note => "便签", ElementKind.Text => "文字", _ => "矩形" },
                Content = new StackPanel { Spacing = 14, Children = { text, colors } },
                PrimaryButtonText = creating ? "添加" : "保存", CloseButtonText = "取消"
            };
            void Validate() => dialog.IsPrimaryButtonEnabled =
                item.Kind != ElementKind.Text || !string.IsNullOrWhiteSpace(text.Text);
            text.TextChanged += (_, _) => Validate();
            Validate();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var updated = item with { Text = text.Text.Trim(), Color = Math.Max(0, colors.SelectedIndex) };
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
            bool active = (string)button.Tag == ActiveTool;
            button.Background = (Brush)Application.Current.Resources[active ? "AccentSoftBrush" : "SurfaceBrush"];
            button.Foreground = (Brush)Application.Current.Resources[active ? "AccentBrush" : "InkPrimaryBrush"];
        }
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
            case "Edit" when SingleNode is { } node: _ = EditAsync(node); break;
            case "Copy": Copy(); break;
            case "Paste": Paste(); break;
            case "All": _selected.UnionWith(_items.Keys); Render(); break;
            case "Save": Save(); break;
            case "Fit": Fit(); break;
            case "Plus": case "Minus": case "Reset":
                ZoomAt(Center, command == "Reset" ? 1 : _view.Zoom * (command == "Plus" ? 1.2 : 1 / 1.2));
                break;
        }
    }

    private void OnEditorKey(object sender, KeyRoutedEventArgs e)
    {
        if (_editing || SpacingFlyout.IsOpen) return;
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
            var action = e.Key switch
            {
                VirtualKey.Z => Down(VirtualKey.Shift) ? "Redo" : "Undo",
                VirtualKey.Y => "Redo", VirtualKey.A => "All", VirtualKey.S => "Save",
                VirtualKey.C => "Copy", VirtualKey.V => "Paste", _ => null
            };
            if (action is null) return;
            Command(action);
        }
        else switch (e.Key)
        {
            case VirtualKey.V: SetTool("Select"); break;
            case VirtualKey.H: SetTool("Pan"); break;
            case VirtualKey.R: SetTool("Rectangle"); break;
            case VirtualKey.T: SetTool("Text"); break;
            case VirtualKey.N: SetTool("Note"); break;
            case VirtualKey.L: SetTool("Arrow"); break;
            case VirtualKey.Delete: Command("Delete"); break;
            case VirtualKey.F2: Command("Edit"); break;
            case VirtualKey.F: Command("Fit"); break;
            default: return;
        }
        e.Handled = true;
    }
}
