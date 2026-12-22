using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace MyWorkTodos;

/// <summary>图文编辑对话框：标题 + 富文本正文（加粗/斜体/列表/图片）+ 优先级 + 截止日期。</summary>
public sealed partial class TodoEditorDialog : ContentDialog
{
    private const uint MaxImagePixelWidth = 1280;   // 插入图片时压缩到的最大像素宽度（控制文件体积）
    private const double MaxImageDisplayWidth = 520; // 编辑器中图片的最大显示宽度

    private readonly TextBox _titleBox;
    private readonly RichEditBox _editor;
    private readonly ComboBox _statusBox;
    private readonly ComboBox _priorityBox;
    private readonly CalendarDatePicker _dueBox;

    public TodoEditorDialog(XamlRoot xamlRoot, TodoItem item, bool isNew)
    {
        XamlRoot = xamlRoot;
        Title = isNew ? "新建待办" : $"编辑待办 · {item.Id}";
        PrimaryButtonText = "保存";
        CloseButtonText = "取消";
        DefaultButton = ContentDialogButton.Primary;
        Resources["ContentDialogMaxWidth"] = 860.0;

        _titleBox = new TextBox
        {
            Header = "标题",
            Text = item.Title,
            PlaceholderText = "做什么？",
            CornerRadius = new CornerRadius(8)
        };

        _editor = new RichEditBox
        {
            Height = 300,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            IsSpellCheckEnabled = false,
            PlaceholderText = "在这里写详细内容，可以设置格式、粘贴或插入图片…",
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (!string.IsNullOrEmpty(item.Content))
            _editor.Document.SetText(TextSetOptions.FormatRtf, item.Content);

        _statusBox = new ComboBox
        {
            Header = "状态",
            ItemsSource = new[] { "待处理", "进行中", "已完成" },
            SelectedIndex = (int)item.Status,
            CornerRadius = new CornerRadius(8),
            Width = 140
        };
        _priorityBox = new ComboBox
        {
            Header = "优先级",
            ItemsSource = new[] { "低优先级", "普通", "高优先级" },
            SelectedIndex = (int)item.Priority,
            CornerRadius = new CornerRadius(8),
            Width = 160
        };
        _dueBox = new CalendarDatePicker
        {
            Header = "截止日期",
            Date = item.DueDate.HasValue ? new DateTimeOffset(item.DueDate.Value) : null,
            CornerRadius = new CornerRadius(8),
            Width = 200
        };

        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        metaRow.Children.Add(_statusBox);
        metaRow.Children.Add(_priorityBox);
        metaRow.Children.Add(_dueBox);

        var panel = new StackPanel { Spacing = 12, Width = 740 };
        panel.Children.Add(_titleBox);
        panel.Children.Add(BuildToolbar());
        panel.Children.Add(_editor);
        panel.Children.Add(metaRow);
        Content = panel;

        PrimaryButtonClick += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(_titleBox.Text))
            {
                args.Cancel = true;
                _titleBox.Focus(FocusState.Programmatic);
            }
        };
    }

    // ---------- 工具栏 ----------

    private UIElement BuildToolbar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };

        bar.Children.Add(ToolButton("\uE8DD", "加粗 (Ctrl+B)", () => _editor.Document.Selection.CharacterFormat.Bold = FormatEffect.Toggle));
        bar.Children.Add(ToolButton("\uE8DB", "斜体 (Ctrl+I)", () => _editor.Document.Selection.CharacterFormat.Italic = FormatEffect.Toggle));
        bar.Children.Add(ToolButton("\uE8DC", "下划线 (Ctrl+U)", () =>
        {
            var cf = _editor.Document.Selection.CharacterFormat;
            cf.Underline = cf.Underline == UnderlineType.None ? UnderlineType.Single : UnderlineType.None;
        }));
        bar.Children.Add(ToolButton("\uE8A0", "删除线", () => _editor.Document.Selection.CharacterFormat.Strikethrough = FormatEffect.Toggle));
        bar.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 6, 6, 6), Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleDividerBrush"] });
        bar.Children.Add(ToolButton("\uE8FD", "项目符号", () => ToggleList(MarkerType.Bullet)));
        bar.Children.Add(ToolButton("\uE9D5", "编号列表", () => ToggleList(MarkerType.Arabic)));
        bar.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 6, 6, 6), Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleDividerBrush"] });

        var imageButton = new Button
        {
            Padding = new Thickness(10, 6, 12, 6),
            CornerRadius = new CornerRadius(6),
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBorderBrush"],
            BorderThickness = new Thickness(1)
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new FontIcon
        {
            Glyph = "\uEB9F",
            FontSize = 14,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["InkSecondaryBrush"]
        });
        content.Children.Add(new TextBlock
        {
            Text = "插入图片",
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["InkSecondaryBrush"]
        });
        imageButton.Content = content;
        imageButton.Click += async (_, _) => await InsertImageAsync();
        bar.Children.Add(imageButton);

        return new Border
        {
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AppCanvasBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 4, 6, 4),
            Child = bar
        };
    }

    private Button ToolButton(string glyph, string tip, Action action)
    {
        var b = new Button
        {
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 14,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["InkSecondaryBrush"]
            },
            Padding = new Thickness(10, 6, 10, 6),
            CornerRadius = new CornerRadius(6),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        ToolTipService.SetToolTip(b, tip);
        b.Click += (_, _) =>
        {
            action();
            _editor.Focus(FocusState.Programmatic);
        };
        return b;
    }

    private void ToggleList(MarkerType type)
    {
        var pf = _editor.Document.Selection.ParagraphFormat;
        pf.ListType = pf.ListType == type ? MarkerType.None : type;
    }

    // ---------- 插入图片 ----------

    private async Task InsertImageAsync()
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }) picker.FileTypeFilter.Add(ext);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file is null) return;

            using var source = await file.OpenAsync(FileAccessMode.Read);
            var decoder = await BitmapDecoder.CreateAsync(source);

            // 压缩：超过最大宽度则等比缩小，并统一编码为 PNG
            uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
            double scale = w > MaxImagePixelWidth ? (double)MaxImagePixelWidth / w : 1.0;
            uint tw = Math.Max(1, (uint)(w * scale)), th = Math.Max(1, (uint)(h * scale));

            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform { ScaledWidth = tw, ScaledHeight = th, InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);

            var png = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, tw, th, 96, 96, pixels.DetachPixelData());
            await encoder.FlushAsync();
            png.Seek(0);

            double display = tw > MaxImageDisplayWidth ? MaxImageDisplayWidth / tw : 1.0;
            _editor.Document.Selection.InsertImage(
                (int)(tw * display), (int)(th * display), 0,
                VerticalCharacterAlignment.Baseline, file.Name, png);
        }
        catch (Exception ex)
        {
            var err = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "插入图片失败",
                Content = ex.Message,
                CloseButtonText = "确定"
            };
            // 当前对话框仍在显示，先隐藏再提示
            Hide();
            await err.ShowAsync();
        }
        finally
        {
            _editor.Focus(FocusState.Programmatic);
        }
    }

    // ---------- 写回数据 ----------

    public void ApplyTo(TodoItem item)
    {
        item.Title = _titleBox.Text.Trim();
        var nextStatus = (TodoStatus)Math.Clamp(_statusBox.SelectedIndex, 0, 2);
        if (item.Status != nextStatus)
        {
            item.Status = nextStatus;
            item.CompletedAt = nextStatus == TodoStatus.Done ? DateTime.Now : null;
        }
        item.Priority = (Priority)Math.Max(_priorityBox.SelectedIndex, 0);
        item.DueDate = _dueBox.Date?.DateTime.Date;

        _editor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var plain);
        _editor.Document.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out var rtf);

        // 去掉图片占位符，统一换行符，得到完整纯文本（供搜索 / MCP 读取）
        plain = plain.Replace("\uFFFC", "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var hasImage = RtfImages.Count(rtf) > 0;

        item.Content = plain.Length == 0 && !hasImage ? "" : rtf;
        item.ContentText = plain;
    }
}
