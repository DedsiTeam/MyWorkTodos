using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace MyWorkTodos;

/// <summary>只读详情对话框：展示事项的全部字段和完整富文本正文。</summary>
public sealed partial class TodoDetailDialog : ContentDialog
{
    private const double DialogWidth = 540;

    public TodoDetailDialog(XamlRoot xamlRoot, TodoItem item)
    {
        XamlRoot = xamlRoot;
        Title = "待办详情";
        Resources["ContentDialogMaxWidth"] = DialogWidth + 60;

        var panel = new StackPanel { Spacing = 14, Width = DialogWidth };
        panel.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["InkPrimaryBrush"],
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(BuildMeta(item));
        panel.Children.Add(BuildContent(item));
        panel.Children.Add(BuildCloseButton());
        Content = panel;
    }

    /// <summary>底部“关闭”按钮：居中显示。不用对话框自带的按钮区，以便控制位置。</summary>
    private Button BuildCloseButton()
    {
        var button = new Button
        {
            Content = "关闭",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            Width = 180,
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };
        button.Click += (_, _) => Hide();
        return button;
    }

    private UIElement BuildMeta(TodoItem item)
    {
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 4; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        AddField(grid, 0, 0, "状态", Value(
            Converters.StatusText(item.Status),
            Converters.StatusBrush(item.Status),
            semiBold: item.Status == TodoStatus.InProgress));
        AddField(grid, 0, 1, "优先级", Value(Converters.PriorityText(item.Priority), Converters.PriorityBrush(item.Priority), semiBold: true));
        AddField(grid, 1, 0, "截止日期", DueValue(item));
        AddField(grid, 1, 1, "创建时间", Value(item.CreatedAt.ToString("yyyy-MM-dd HH:mm")));
        AddField(grid, 2, 0, "完成时间", item.CompletedAt is { } completed
            ? Value(completed.ToString("yyyy-MM-dd HH:mm"))
            : Value("—", muted: true));
        AddField(grid, 2, 1, "图片", item.ImageCount > 0
            ? Value($"{item.ImageCount} 张")
            : Value("无", muted: true));
        AddField(grid, 3, 0, "事项 ID", BuildIdValue(item.Id), columnSpan: 2);

        return new Border
        {
            Background = (Brush)Application.Current.Resources["AppCanvasBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 14),
            Child = grid
        };
    }

    private static UIElement DueValue(TodoItem item)
    {
        if (item.DueDate is not { } due) return Value("未设置", muted: true);
        return Value($"{due:yyyy-MM-dd}（{Converters.DueText(due)}）");
    }

    private static void AddField(Grid grid, int row, int column, string label, UIElement value, int columnSpan = 1)
    {
        var block = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Left };
        block.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = (Brush)Application.Current.Resources["InkMutedBrush"]
        });
        block.Children.Add(value);
        Grid.SetRow(block, row);
        Grid.SetColumn(block, column);
        Grid.SetColumnSpan(block, columnSpan);
        grid.Children.Add(block);
    }

    private static TextBlock Value(string text, Brush? foreground = null, bool muted = false, bool semiBold = false)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Opacity = muted ? 0.45 : 1,
            FontWeight = semiBold ? FontWeights.SemiBold : FontWeights.Normal
        };
        // 注意：不能把 Foreground 设为 null，否则文字会变成透明。仅在有值时才设置。
        if (foreground is not null) tb.Foreground = foreground;
        return tb;
    }

    private static UIElement BuildIdValue(string id)
    {
        var icon = new FontIcon { Glyph = "\uE8C8", FontSize = 11, Opacity = 0.7 };
        var button = new Button
        {
            Content = icon,
            Padding = new Thickness(6, 2, 6, 2),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(button, "复制事项 ID");
        button.Click += async (_, _) =>
        {
            try
            {
                var data = new DataPackage();
                data.SetText(id);
                Clipboard.SetContent(data);
            }
            catch
            {
                return;
            }

            icon.Glyph = "\uE73E";
            await Task.Delay(1200);
            icon.Glyph = "\uE8C8";
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        row.Children.Add(new TextBlock
        {
            Text = id,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(button);
        return row;
    }

    private static UIElement BuildContent(TodoItem item)
    {
        var section = new StackPanel { Spacing = 6 };
        section.Children.Add(new TextBlock
        {
            Text = "正文",
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = (Brush)Application.Current.Resources["InkMutedBrush"]
        });

        if (string.IsNullOrEmpty(item.Content) && string.IsNullOrWhiteSpace(item.ContentText))
        {
            section.Children.Add(new TextBlock { Text = "没有正文", FontSize = 13, Opacity = 0.45 });
            return section;
        }

        var editor = new RichEditBox
        {
            Height = 220,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            IsSpellCheckEnabled = false,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 8, 10, 8)
        };
        // 先写入再设为只读。只读状态下 SetText 会被拒绝（0x80070005）。
        try
        {
            if (!string.IsNullOrEmpty(item.Content))
                editor.Document.SetText(TextSetOptions.FormatRtf, item.Content);
            else
                editor.Document.SetText(TextSetOptions.None, item.ContentText);
        }
        catch
        {
            editor.Document.SetText(TextSetOptions.None, item.ContentText ?? "");
        }
        editor.Document.Selection.SetRange(0, 0);
        editor.IsReadOnly = true;

        section.Children.Add(new Border
        {
            BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = editor
        });
        return section;
    }
}
