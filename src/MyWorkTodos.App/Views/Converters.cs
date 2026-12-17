using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace MyWorkTodos;

/// <summary>供 XAML 中 x:Bind 函数绑定使用的静态辅助方法。</summary>
public static class Converters
{
    private static readonly Color Accent = Color.FromArgb(255, 123, 95, 231);          // #7B5FE7
    private static readonly Color AccentTint = Color.FromArgb(255, 242, 239, 253);     // #F2EFFD
    private static readonly Color InkPrimary = Color.FromArgb(255, 17, 17, 20);        // #111114
    private static readonly Color InkSecondary = Color.FromArgb(255, 63, 63, 70);      // #3F3F46
    private static readonly Color InkMuted = Color.FromArgb(255, 113, 113, 122);       // #71717A
    private static readonly Color DoneText = Color.FromArgb(255, 82, 82, 91);          // #52525B
    private static readonly Color NeutralPillBg = Color.FromArgb(255, 241, 241, 244);  // #F1F1F4
    private static readonly Color SubtlePillBg = Color.FromArgb(255, 247, 247, 249);   // #F7F7F9
    private static readonly Color DonePillBg = Color.FromArgb(255, 237, 237, 239);     // #EDEDEF
    private static readonly Color TransparentColor = Color.FromArgb(0, 0, 0, 0);

    private static Color PriorityColor(Priority p) => p switch
    {
        Priority.High => Accent,
        Priority.Low => InkMuted,
        _ => InkSecondary
    };

    public static string PriorityText(Priority p) => p switch
    {
        Priority.High => "高优先级",
        Priority.Low => "低优先级",
        _ => "普通"
    };

    /// <summary>优先级文字颜色。</summary>
    public static Brush PriorityBrush(Priority p) => new SolidColorBrush(PriorityColor(p));

    /// <summary>优先级标签底色。</summary>
    public static Brush PriorityTintBrush(Priority p) => new SolidColorBrush(p switch
    {
        Priority.High => AccentTint,
        Priority.Low => SubtlePillBg,
        _ => NeutralPillBg
    });

    public static TextDecorations DoneDecorations(bool done) =>
        done ? TextDecorations.Strikethrough : TextDecorations.None;

    public static double DoneOpacity(bool done) => done ? 0.5 : 1.0;

    public static Visibility DoneTagVisibility(bool done) =>
        done ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility EditVisibility(bool done) =>
        done ? Visibility.Collapsed : Visibility.Visible;

    public static Brush DoneTagBrush() => new SolidColorBrush(DoneText);

    public static Brush DoneTagTintBrush() => new SolidColorBrush(DonePillBg);

    public static string StatusText(TodoStatus status) => status switch
    {
        TodoStatus.InProgress => "进行中",
        TodoStatus.Done => "已完成",
        _ => "待处理"
    };

    public static Brush StatusBrush(TodoStatus status) => new SolidColorBrush(status switch
    {
        TodoStatus.InProgress => Accent,
        TodoStatus.Done => DoneText,
        _ => InkMuted
    });

    public static Brush StatusTintBrush(TodoStatus status) => new SolidColorBrush(status switch
    {
        TodoStatus.InProgress => AccentTint,
        TodoStatus.Done => DonePillBg,
        _ => SubtlePillBg
    });

    public static string DoneToggleToolTip(bool done) =>
        done ? "标记为待处理" : "标记为已完成";

    public static string CreatedText(DateTime created) =>
        created.ToString("yyyy-MM-dd HH:mm");

    /// <summary>按天分组时的标题：年月日。</summary>
    public static string CreatedGroupHeader(DateTime created) =>
        created.Date.ToString("yyyy年M月d日");

    public static Brush CardBorderBrush(bool selected, bool hovered)
    {
        var color = (selected, hovered) switch
        {
            (true, _) => Accent,                                  // #7B5FE7
            (false, true) => Color.FromArgb(255, 207, 207, 216),  // #CFCFD8
            _ => Color.FromArgb(255, 231, 231, 236)               // #E7E7EC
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
        return new SolidColorBrush(overdue ? Accent : InkMuted);
    }

    public static Brush DueTintBrush(DateTime? due, bool done)
    {
        var overdue = !done && due is { } d && d.Date < DateTime.Today;
        return new SolidColorBrush(overdue ? AccentTint : TransparentColor);
    }

    public static ImageSource? TodoThumbnail(string? rtf) =>
        WinUiRtfThumbnails.GetOrCreate(rtf);
}
