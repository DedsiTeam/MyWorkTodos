using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace MyWorkTodos;

/// <summary>供 XAML 中 x:Bind 函数绑定使用的静态辅助方法。</summary>
public static class Converters
{
    private static readonly Color High = Color.FromArgb(255, 229, 72, 77);
    private static readonly Color Normal = Color.FromArgb(255, 70, 71, 174);   // 主题色 #4647AE
    private static readonly Color Low = Color.FromArgb(255, 48, 164, 108);
    private static readonly Color Overdue = Color.FromArgb(255, 229, 72, 77);
    private static readonly Color Muted = Color.FromArgb(255, 128, 128, 140);

    private static Color PriorityColor(Priority p) => p switch
    {
        Priority.High => High,
        Priority.Low => Low,
        _ => Normal
    };

    public static string PriorityText(Priority p) => p switch
    {
        Priority.High => "高优先级",
        Priority.Low => "低优先级",
        _ => "普通"
    };

    /// <summary>左侧色条与文字颜色。</summary>
    public static Brush PriorityBrush(Priority p) => new SolidColorBrush(PriorityColor(p));

    /// <summary>标签底色：同色系 16% 透明度。</summary>
    public static Brush PriorityTintBrush(Priority p)
    {
        var c = PriorityColor(p);
        return new SolidColorBrush(Color.FromArgb(40, c.R, c.G, c.B));
    }

    public static TextDecorations DoneDecorations(bool done) =>
        done ? TextDecorations.Strikethrough : TextDecorations.None;

    public static double DoneOpacity(bool done) => done ? 0.5 : 1.0;

    public static Visibility DoneTagVisibility(bool done) =>
        done ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility EditVisibility(bool done) =>
        done ? Visibility.Collapsed : Visibility.Visible;

    public static Brush DoneTagBrush() => new SolidColorBrush(Low);

    public static Brush DoneTagTintBrush() => new SolidColorBrush(Color.FromArgb(40, Low.R, Low.G, Low.B));

    public static string CreatedText(DateTime created) =>
        "创建于 " + created.ToString("yyyy-MM-dd HH:mm");

    /// <summary>按天分组时的标题：年月日。</summary>
    public static string CreatedGroupHeader(DateTime created) =>
        created.Date.ToString("yyyy年M月d日");

    public static Brush CardBrush(bool selected, bool hovered)
    {
        var color = (selected, hovered) switch
        {
            (true, true) => Color.FromArgb(255, 231, 231, 248),
            (true, false) => Color.FromArgb(255, 236, 236, 250),
            (false, true) => Color.FromArgb(255, 248, 248, 253),
            _ => Color.FromArgb(255, 255, 255, 255)
        };
        return new SolidColorBrush(color);
    }

    public static string DueText(DateTime? due)
    {
        if (due is not { } d) return "";
        var days = (d.Date - DateTime.Today).Days;
        return days switch
        {
            0 => "今天",
            1 => "明天",
            2 => "后天",
            -1 => "昨天",
            < -1 => $"已逾期 {-days} 天",
            _ => d.ToString("M月d日")
        };
    }

    public static Visibility DueVisibility(DateTime? due) =>
        due.HasValue ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility BoolVisibility(bool value) =>
        value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility TextVisibility(string? text) =>
        string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility CountVisibility(int count) =>
        count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public static Brush DueBrush(DateTime? due, bool done)
    {
        var overdue = !done && due is { } d && d.Date < DateTime.Today;
        return new SolidColorBrush(overdue ? Overdue : Muted);
    }
}
