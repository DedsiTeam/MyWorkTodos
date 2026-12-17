using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MyWorkTodos;

public sealed partial class CanvasEditor
{
    private const string TransparentHex = "transparent";

    private sealed record ColorPreset(string Name, string Hex, string? BorderHex = null);
    private sealed record FontPreset(string Label, string? Family);
    private sealed record CopiedStyle(
        double Width, double Height, string FillHex, string BorderHex, double? StrokeWidth, string TextHex,
        double FontSize, string? FontFamily, bool Bold,
        CanvasTextAlign TextAlign, CanvasVerticalAlign TextVAlign);

    private CopiedStyle? _copiedStyle;

    // 12 个柔和卡片背景色（含当前主题浅紫 #F2EFFD；前 6 个兼容旧版 Color 索引）
    private static readonly ColorPreset[] FillPresets =
    [
        new("金黄", "#FFF0AA", "#936212"),
        new("薄荷", "#C9F3DF", "#197456"),
        new("天蓝", "#D5E9FF", "#2669BC"),
        new("主题浅紫", "#F2EFFD", "#7B5FE7"),
        new("珊瑚", "#FFDAD2", "#BF4737"),
        new("灰白", "#EEF0F5", "#5A6075"),
        new("暖杏", "#FFE2C4", "#B8601C"),
        new("樱粉", "#FCD8EA", "#B43E78"),
        new("冰青", "#CCF3F6", "#167A89"),
        new("嫩绿", "#E2F5C8", "#4D7E1E"),
        new("主题紫", "#7B5FE7", "#563CBF"),
        new("纯白", "#FFFFFF", "#B8BFCE")
    ];

    // 12 个高对比度文字/边框/连线色（首位为当前应用主题色 #7B5FE7）
    private static readonly ColorPreset[] TextPresets =
    [
        new("主题紫", "#7B5FE7"),
        new("深墨", "#252634"),
        new("石板灰", "#5A6075"),
        new("浅灰", "#8B92A6"),
        new("纯白", "#FFFFFF"),
        new("砖红", "#C83E32"),
        new("暖橙", "#CC6418"),
        new("琥珀", "#9A6700"),
        new("翠绿", "#197A54"),
        new("青碧", "#0F7C8C"),
        new("钴蓝", "#2262C6"),
        new("玫红", "#B83280")
    ];

    private static readonly FontPreset[] FontPresets =
    [
        new("默认", null),
        new("微软雅黑", "Microsoft YaHei UI"),
        new("黑体", "SimHei"),
        new("宋体", "SimSun"),
        new("楷体", "KaiTi"),
        new("Segoe UI", "Segoe UI"),
        new("等宽代码", "Consolas")
    ];

    private static readonly double[] FontSizePresets = [12, 14, 16, 18, 20, 24, 28, 32, 40, 48];

    private static readonly List<string> RecentFillColors = [];
    private static readonly List<string> RecentTextColors = [];
    private static readonly Dictionary<string, string> PresetBorderMap =
        FillPresets.ToDictionary(p => p.Hex, p => p.BorderHex ?? "#5A6075", StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, SolidColorBrush> _brushCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FontFamily> _fontCache = new(StringComparer.OrdinalIgnoreCase);

    private bool HasOpenStyleFlyout =>
        FillFlyout.IsOpen || BorderFlyout.IsOpen || TextColorFlyout.IsOpen || FontSizeFlyout.IsOpen ||
        FontFamilyFlyout.IsOpen || ArrowColorFlyout.IsOpen || ArrowWidthFlyout.IsOpen;

    private SolidColorBrush CachedBrush(string hex)
    {
        if (_brushCache.TryGetValue(hex, out var brush)) return brush;
        var color = ParseHex(hex, Color.FromArgb(255, 0x25, 0x26, 0x34));
        brush = new SolidColorBrush(color);
        _brushCache[hex] = brush;
        return brush;
    }

    private static Color ParseHex(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#")) span = span[1..];
        if (span.Length == 6 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return fallback;
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static string DarkenHex(string hex, double factor = 0.68)
    {
        var c = ParseHex(hex, Color.FromArgb(255, 0x81, 0x86, 0x9B));
        return $"#{(byte)(c.R * factor):X2}{(byte)(c.G * factor):X2}{(byte)(c.B * factor):X2}";
    }

    private static int LegacyIndex(CanvasElement item) => Math.Clamp(item.Color, 0, 5);

    private string EffectiveFillHex(CanvasElement item)
    {
        if (item.Kind == ElementKind.Text) return TransparentHex;
        if (!string.IsNullOrWhiteSpace(item.FillHex)) return item.FillHex;
        return FillPresets[LegacyIndex(item)].Hex;
    }

    private SolidColorBrush EffectiveFillBrush(CanvasElement item)
    {
        var hex = EffectiveFillHex(item);
        return string.Equals(hex, TransparentHex, StringComparison.OrdinalIgnoreCase)
            ? _transparent
            : CachedBrush(hex);
    }

    private static bool IsShape(ElementKind kind) =>
        kind is ElementKind.Rectangle or ElementKind.Ellipse or ElementKind.Diamond;

    private string EffectiveBorderHex(CanvasElement item)
    {
        if (!string.IsNullOrWhiteSpace(item.BorderHex)) return item.BorderHex;
        if (!IsShape(item.Kind)) return TransparentHex;
        var fill = EffectiveFillHex(item);
        if (string.Equals(fill, TransparentHex, StringComparison.OrdinalIgnoreCase))
            return EffectiveTextHex(item);
        if (PresetBorderMap.TryGetValue(fill, out var presetBorder))
            return presetBorder;
        return DarkenHex(fill);
    }

    private static double EffectiveNodeStrokeWidth(CanvasElement item) =>
        item.StrokeWidth is > 0
            ? item.StrokeWidth.Value
            : (IsShape(item.Kind) && CanvasShapes.Resolve(item).IsOpenStroke ? 2.0 : 1.0);

    private SolidColorBrush EffectiveBorderBrush(CanvasElement item, bool selected)
    {
        var hex = EffectiveBorderHex(item);
        bool hasCustomVisible = !string.IsNullOrWhiteSpace(item.BorderHex) &&
            !string.Equals(hex, TransparentHex, StringComparison.OrdinalIgnoreCase);
        // 单选且已自定义可见边框色时，实时显示真实边框色（四周 8 个紫色手柄已标明选中状态）
        if (selected && !(SingleNode?.Id == item.Id && hasCustomVisible))
            return _accent;
        if (string.Equals(hex, TransparentHex, StringComparison.OrdinalIgnoreCase))
            return _transparent;
        return CachedBrush(hex);
    }

    private string EffectiveTextHex(CanvasElement item)
    {
        if (!string.IsNullOrWhiteSpace(item.TextHex)) return item.TextHex;
        return item.Kind == ElementKind.Text
            ? FillPresets[LegacyIndex(item)].BorderHex ?? "#252634"
            : "#252634";
    }

    private SolidColorBrush EffectiveTextBrush(CanvasElement item) => CachedBrush(EffectiveTextHex(item));

    private string EffectiveArrowHex(CanvasElement link) =>
        !string.IsNullOrWhiteSpace(link.TextHex) ? link.TextHex : "#7B5FE7";

    private SolidColorBrush EffectiveArrowBrush(CanvasElement link) => CachedBrush(EffectiveArrowHex(link));

    private CanvasElement[] SelectedArrows() =>
        _items.Values.Where(i => i.Kind == ElementKind.Arrow && _selected.Contains(i.Id)).ToArray();

    private static double EffectiveFontSize(CanvasElement item) =>
        item.FontSize is > 0 ? Math.Clamp(item.FontSize.Value, 10, 96) : (item.Kind == ElementKind.Text ? 21 : 16);

    private FontFamily EffectiveFontFamily(CanvasElement item)
    {
        var name = string.IsNullOrWhiteSpace(item.FontFamily) ? "Microsoft YaHei UI" : item.FontFamily;
        if (_fontCache.TryGetValue(name, out var cached)) return cached;
        cached = new FontFamily(name);
        _fontCache[name] = cached;
        return cached;
    }

    private static TextAlignment EffectiveTextAlign(CanvasElement item)
    {
        var align = item.TextAlign ?? (IsShape(item.Kind) ? CanvasTextAlign.Center : CanvasTextAlign.Left);
        return align switch
        {
            CanvasTextAlign.Center => TextAlignment.Center,
            CanvasTextAlign.Right => TextAlignment.Right,
            _ => TextAlignment.Left
        };
    }

    private static VerticalAlignment EffectiveVerticalAlign(CanvasElement item)
    {
        var align = item.TextVAlign ?? (IsShape(item.Kind) ? CanvasVerticalAlign.Center : CanvasVerticalAlign.Top);
        return align switch
        {
            CanvasVerticalAlign.Center => VerticalAlignment.Center,
            CanvasVerticalAlign.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Top
        };
    }

    private CanvasElement[] SelectedNodes() =>
        _items.Values.Where(i => i.Kind != ElementKind.Arrow && _selected.Contains(i.Id)).ToArray();

    private void InitStyleControls()
    {
        BuildColorGrid(FillPresetGrid, FillPresets, hex => ApplyFillColor(hex, isCustom: false));
        BuildColorGrid(BorderPresetGrid, TextPresets, hex => ApplyBorderColor(hex, isCustom: false));
        BuildColorGrid(TextPresetGrid, TextPresets, hex => ApplyTextColor(hex, isCustom: false));
        BuildColorGrid(ArrowPresetGrid, TextPresets, hex => ApplyArrowColor(hex, isCustom: false));

        FontFamilyList.Children.Clear();
        foreach (var preset in FontPresets)
        {
            var family = preset.Family;
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Height = 34,
                CornerRadius = new(8),
                Tag = family ?? "",
                Content = new TextBlock
                {
                    Text = preset.Label,
                    FontFamily = family is null ? new FontFamily("Microsoft YaHei UI") : new FontFamily(family),
                    FontSize = 14
                }
            };
            btn.Click += (_, _) =>
            {
                ApplyToSelectedNodes(n => n with { FontFamily = family });
                FontFamilyFlyout.Hide();
            };
            FontFamilyList.Children.Add(btn);
        }

        FontSizeGrid.Children.Clear();
        for (int i = 0; i < FontSizePresets.Length; i++)
        {
            var size = FontSizePresets[i];
            var btn = new Button
            {
                Content = ((int)size).ToString(CultureInfo.InvariantCulture),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Height = 32,
                Padding = new(0),
                CornerRadius = new(8),
                Tag = size
            };
            btn.Click += (_, _) =>
            {
                ApplyToSelectedNodes(n => n with { FontSize = size });
                FontSizeFlyout.Hide();
            };
            Grid.SetRow(btn, i / 5);
            Grid.SetColumn(btn, i % 5);
            FontSizeGrid.Children.Add(btn);
        }
    }

    private void BuildColorGrid(Grid grid, ColorPreset[] presets, Action<string> onPick)
    {
        grid.Children.Clear();
        for (int i = 0; i < presets.Length; i++)
        {
            var preset = presets[i];
            var btn = CreateSwatchButton(preset.Hex, preset.Name, () => onPick(preset.Hex));
            Grid.SetRow(btn, i / 6);
            Grid.SetColumn(btn, i % 6);
            grid.Children.Add(btn);
        }
    }

    private Button CreateSwatchButton(string hex, string tooltip, Action onClick)
    {
        var btn = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new(0),
            CornerRadius = new(8),
            Background = CachedBrush(hex),
            BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"],
            BorderThickness = new(1),
            Tag = hex
        };
        ToolTipService.SetToolTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void RebuildRecentSwatches(StackPanel panel, TextBlock label, List<string> recent, Action<string> onPick)
    {
        panel.Children.Clear();
        bool hasAny = recent.Count > 0;
        label.Visibility = panel.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;
        foreach (var hex in recent)
            panel.Children.Add(CreateSwatchButton(hex, hex, () => onPick(hex)));
    }

    private static void RecordRecent(List<string> recent, string hex)
    {
        recent.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, hex);
        if (recent.Count > 6) recent.RemoveRange(6, recent.Count - 6);
    }

    private void ApplyToSelectedNodes(Func<CanvasElement, CanvasElement> transform)
    {
        if (_editing || _pointer != null) return;
        var nodes = SelectedNodes().Where(n => !n.Locked).ToArray();
        if (nodes.Length == 0) return;
        var next = new Dictionary<string, CanvasElement>(_items);
        bool changed = false;
        foreach (var node in nodes)
        {
            var updated = transform(node);
            if (updated != node)
            {
                next[node.Id] = updated;
                changed = true;
            }
        }
        if (changed) Commit(next);
        Focus(FocusState.Programmatic);
    }

    private void ApplyFillColor(string hex, bool isCustom)
    {
        if (isCustom && !string.Equals(hex, TransparentHex, StringComparison.OrdinalIgnoreCase))
            RecordRecent(RecentFillColors, hex);
        ApplyToSelectedNodes(n => n.Kind == ElementKind.Text ? n : n with { FillHex = hex });
        FillFlyout.Hide();
    }

    private void ApplyBorderColor(string hex, bool isCustom)
    {
        if (isCustom && !string.Equals(hex, TransparentHex, StringComparison.OrdinalIgnoreCase))
            RecordRecent(RecentTextColors, hex);
        ApplyToSelectedNodes(n => n.Kind == ElementKind.Text ? n : n with { BorderHex = hex });
        BorderFlyout.Hide();
    }

    private void ApplyTextColor(string hex, bool isCustom)
    {
        if (isCustom) RecordRecent(RecentTextColors, hex);
        ApplyToSelectedNodes(n => n with { TextHex = hex });
        TextColorFlyout.Hide();
    }

    private void ApplyToSelectedArrows(Func<CanvasElement, CanvasElement> transform)
    {
        if (_editing || _pointer != null) return;
        var arrows = SelectedArrows();
        if (arrows.Length == 0) return;
        var next = new Dictionary<string, CanvasElement>(_items);
        bool changed = false;
        foreach (var arrow in arrows)
        {
            var updated = transform(arrow);
            if (updated != arrow)
            {
                next[arrow.Id] = updated;
                changed = true;
            }
        }
        if (changed) Commit(next);
        Focus(FocusState.Programmatic);
    }

    private void ApplyArrowColor(string hex, bool isCustom)
    {
        if (isCustom) RecordRecent(RecentTextColors, hex);
        ApplyToSelectedArrows(a => a with { TextHex = hex });
        ArrowColorFlyout.Hide();
    }

    private void UpdateStylePanel(CanvasElement[] nodes)
    {
        var arrows = SelectedArrows();
        bool canShow = ActiveTool == "Select" && _pointer == null && !HasActiveDrawerDrag;
        bool allLocked = nodes.Length > 0 && nodes.All(n => n.Locked);
        bool showLocked = canShow && allLocked;
        bool showNodes = canShow && nodes.Length >= 1 && !allLocked;
        bool showArrows = canShow && nodes.Length == 0 && arrows.Length >= 1;
        LockedPanel.Visibility = showLocked ? Visibility.Visible : Visibility.Collapsed;
        StylePanel.Visibility = showNodes ? Visibility.Visible : Visibility.Collapsed;
        ArrowPanel.Visibility = showArrows ? Visibility.Visible : Visibility.Collapsed;

        if (showLocked)
        {
            PositionSelectionToolbar(nodes);
            return;
        }

        if (showArrows)
        {
            var firstArrow = arrows[0];
            ArrowSwatch.Background = EffectiveArrowBrush(firstArrow);
            var sw = firstArrow.StrokeWidth ?? 2;
            ArrowWidthLabel.Text = sw switch
            {
                <= 1.6 => "细",
                <= 2.4 => "常规",
                <= 3.5 => "粗",
                _ => "特粗"
            };
            UpdateAlignButton(ArrowDashedButton, arrows.All(a => a.Dashed));
            UpdateAlignButton(ArrowBidirButton, arrows.All(a => a.Bidirectional));
            UpdateAlignButton(ArrowAnimatedButton, arrows.All(a => a.Animated));
            ArrowLabelButton.Visibility = arrows.Length == 1 ? Visibility.Visible : Visibility.Collapsed;
            PositionSelectionToolbarForArrows(arrows);
            return;
        }
        if (!showNodes) return;

        var first = nodes[0];
        bool anyFillable = nodes.Any(n => n.Kind != ElementKind.Text && n.Kind != ElementKind.Image);
            bool anyCard = nodes.Any(n => n.Kind != ElementKind.Text);
            FillColorButton.Visibility = anyFillable ? Visibility.Visible : Visibility.Collapsed;
            BorderColorButton.Visibility = anyCard ? Visibility.Visible : Visibility.Collapsed;
            FillDivider.Visibility = anyCard ? Visibility.Visible : Visibility.Collapsed;

            if (anyCard)
            {
                var card = nodes.First(n => n.Kind != ElementKind.Text);
                var fillHex = EffectiveFillHex(card);
                bool transparent = string.Equals(fillHex, TransparentHex, StringComparison.OrdinalIgnoreCase);
                FillSwatch.Background = transparent ? _transparent : CachedBrush(fillHex);
                FillSlash.Visibility = transparent ? Visibility.Visible : Visibility.Collapsed;

                var borderHex = EffectiveBorderHex(card);
                bool noBorder = string.Equals(borderHex, TransparentHex, StringComparison.OrdinalIgnoreCase);
                BorderSwatch.BorderBrush = noBorder
                    ? (Brush)Application.Current.Resources["CardBorderBrush"]
                    : CachedBrush(borderHex);
                BorderSlash.Visibility = noBorder ? Visibility.Visible : Visibility.Collapsed;
            }

            TextSwatch.Background = EffectiveTextBrush(first);

            var fontLabel = FontPresets.FirstOrDefault(p =>
                string.Equals(p.Family ?? "", first.FontFamily ?? "", StringComparison.OrdinalIgnoreCase))?.Label
                ?? first.FontFamily ?? "默认";
            FontFamilyLabel.Text = fontLabel;

            var size = EffectiveFontSize(first);
            FontSizeLabel.Text = ((int)Math.Round(size)).ToString(CultureInfo.InvariantCulture);

            bool allBold = nodes.All(n => n.Bold);
            BoldButton.Background = (Brush)Application.Current.Resources[allBold ? "AccentSoftBrush" : "SurfaceBrush"];
            BoldButton.Foreground = (Brush)Application.Current.Resources[allBold ? "AccentBrush" : "InkPrimaryBrush"];

            var align = first.TextAlign ?? (IsShape(first.Kind) ? CanvasTextAlign.Center : CanvasTextAlign.Left);
            UpdateAlignButton(AlignLeftButton, align == CanvasTextAlign.Left);
            UpdateAlignButton(AlignCenterButton, align == CanvasTextAlign.Center);
            UpdateAlignButton(AlignRightButton, align == CanvasTextAlign.Right);

            var vAlign = first.TextVAlign ?? (IsShape(first.Kind) ? CanvasVerticalAlign.Center : CanvasVerticalAlign.Top);
            UpdateAlignButton(VAlignTopButton, vAlign == CanvasVerticalAlign.Top);
            UpdateAlignButton(VAlignCenterButton, vAlign == CanvasVerticalAlign.Center);
            UpdateAlignButton(VAlignBottomButton, vAlign == CanvasVerticalAlign.Bottom);

            CopyStyleButton.Visibility = nodes.Length == 1 ? Visibility.Visible : Visibility.Collapsed;
            PasteStyleButton.Visibility = _copiedStyle != null ? Visibility.Visible : Visibility.Collapsed;

        PositionSelectionToolbar(nodes);
    }

    private void SelectionToolbarChanged(object sender, SizeChangedEventArgs e)
    {
        var nodes = SelectedNodes();
        if ((StylePanel.Visibility == Visibility.Visible || LockedPanel.Visibility == Visibility.Visible) && nodes.Length > 0)
            PositionSelectionToolbar(nodes);
        else if (ArrowPanel.Visibility == Visibility.Visible)
        {
            var arrows = SelectedArrows();
            if (arrows.Length > 0) PositionSelectionToolbarForArrows(arrows);
        }
    }

    private void PositionSelectionToolbarForArrows(CanvasElement[] arrows)
    {
        var pts = new List<Windows.Foundation.Point>();
        foreach (var a in arrows)
            if (_segments.TryGetValue(a.Id, out var seg))
            {
                pts.Add(new((seg.Start.X + seg.End.X) / 2, (seg.Start.Y + seg.End.Y) / 2));
            }
        if (pts.Count == 0) return;
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        PositionSelectionToolbarAtRect(minX, minY, maxX, maxY);
    }

    private void PositionSelectionToolbar(CanvasElement[] nodes)
    {
        if (nodes.Length == 0) return;
        var topLeft = Screen(nodes.Min(n => n.X), nodes.Min(n => n.Y));
        var bottomRight = Screen(nodes.Max(n => n.X + n.Width), nodes.Max(n => n.Y + n.Height));
        PositionSelectionToolbarAtRect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    private void PositionSelectionToolbarAtRect(double left, double top, double right, double bottom)
    {
        if (Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0) return;

        double w = SelectionToolbar.ActualWidth;
        double h = SelectionToolbar.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            SelectionToolbar.Measure(new Windows.Foundation.Size(Surface.ActualWidth, Surface.ActualHeight));
            w = SelectionToolbar.DesiredSize.Width;
            h = SelectionToolbar.DesiredSize.Height;
        }
        if (w <= 0 || h <= 0) return;

        const double gap = 14;
        double leftSafe = ShapeDrawer.Visibility == Visibility.Visible ? 332
            : TodoDrawer.Visibility == Visibility.Visible ? 360 : 74;
        double maxX = Math.Max(leftSafe, Surface.ActualWidth - w - 16);
        double x = Math.Clamp((left + right - w) / 2, leftSafe, maxX);

        double y = top - h - gap;
        if (y < 12)
        {
            double below = bottom + gap;
            y = below + h <= Surface.ActualHeight - 16 ? below : 12;
        }
        double maxY = Math.Max(12, Surface.ActualHeight - h - 16);
        y = Math.Clamp(y, 12, maxY);

        SelectionToolbarOffset.X = x;
        SelectionToolbarOffset.Y = y;
    }

    private void ArrowColorFlyoutOpening(object sender, object e)
    {
        ArrowCustomPanel.Visibility = Visibility.Collapsed;
        RebuildRecentSwatches(RecentArrowPanel, RecentArrowLabel, RecentTextColors, hex => ApplyArrowColor(hex, isCustom: false));
        var first = SelectedArrows().FirstOrDefault();
        if (first != null)
            ArrowColorPicker.Color = ParseHex(EffectiveArrowHex(first), Color.FromArgb(255, 0x81, 0x86, 0x9B));
    }

    private void ToggleArrowCustomClick(object sender, RoutedEventArgs e) =>
        ArrowCustomPanel.Visibility = ArrowCustomPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;

    private void ApplyArrowCustomClick(object sender, RoutedEventArgs e) =>
        ApplyArrowColor(ToHex(ArrowColorPicker.Color), isCustom: true);

    private void ArrowWidthClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } ||
            !double.TryParse(tag, CultureInfo.InvariantCulture, out var width)) return;
        ApplyToSelectedArrows(a => a with { StrokeWidth = width });
        ArrowWidthFlyout.Hide();
    }

    private void ArrowDashedClick(object sender, RoutedEventArgs e)
    {
        var arrows = SelectedArrows();
        if (arrows.Length == 0) return;
        bool next = !arrows.All(a => a.Dashed);
        ApplyToSelectedArrows(a => a with { Dashed = next });
    }

    private void ArrowBidirClick(object sender, RoutedEventArgs e)
    {
        var arrows = SelectedArrows();
        if (arrows.Length == 0) return;
        bool next = !arrows.All(a => a.Bidirectional);
        ApplyToSelectedArrows(a => a with { Bidirectional = next });
    }

    private void ArrowAnimatedClick(object sender, RoutedEventArgs e)
    {
        var arrows = SelectedArrows();
        if (arrows.Length == 0) return;
        bool next = !arrows.All(a => a.Animated);
        ApplyToSelectedArrows(a => a with { Animated = next });
    }

    private void ArrowLabelClick(object sender, RoutedEventArgs e)
    {
        var arrows = SelectedArrows();
        if (arrows.Length == 1) _ = EditAsync(arrows[0]);
    }

    private void CopyStyle()
    {
        if (SingleNode is not { } node) return;
        var hAlign = node.TextAlign ?? (IsShape(node.Kind) ? CanvasTextAlign.Center : CanvasTextAlign.Left);
        var vAlign = node.TextVAlign ?? (IsShape(node.Kind) ? CanvasVerticalAlign.Center : CanvasVerticalAlign.Top);
        _copiedStyle = new CopiedStyle(
            node.Width,
            node.Height,
            EffectiveFillHex(node),
            EffectiveBorderHex(node),
            node.StrokeWidth,
            EffectiveTextHex(node),
            EffectiveFontSize(node),
            node.FontFamily,
            node.Bold,
            hAlign,
            vAlign);
        PasteStyleButton.Visibility = Visibility.Visible;
        PositionSelectionToolbar(SelectedNodes());
        _ = FlashStatusAsync("已复制样式");
    }

    private void PasteStyle()
    {
        if (_copiedStyle is not { } s) return;
        ApplyToSelectedNodes(n => n.Kind == ElementKind.Text
            ? n with
            {
                Width = s.Width,
                Height = s.Height,
                TextHex = s.TextHex,
                FontSize = s.FontSize,
                FontFamily = s.FontFamily,
                Bold = s.Bold,
                TextAlign = s.TextAlign,
                TextVAlign = s.TextVAlign
            }
            : n with
            {
                Width = s.Width,
                Height = s.Height,
                FillHex = s.FillHex,
                BorderHex = s.BorderHex,
                StrokeWidth = s.StrokeWidth,
                TextHex = s.TextHex,
                FontSize = s.FontSize,
                FontFamily = s.FontFamily,
                Bold = s.Bold,
                TextAlign = s.TextAlign,
                TextVAlign = s.TextVAlign
            });
    }

    private async Task FlashStatusAsync(string message)
    {
        Status.Text = message;
        await Task.Delay(1800);
        if (IsLoaded && Status.Text == message)
            Status.Text = _dirty ? "待保存" : "已保存";
    }

    private void CopyStyleClick(object sender, RoutedEventArgs e)
    {
        CopyStyle();
        Focus(FocusState.Programmatic);
    }

    private void PasteStyleClick(object sender, RoutedEventArgs e)
    {
        PasteStyle();
        Focus(FocusState.Programmatic);
    }

    private static void UpdateAlignButton(Button button, bool active)
    {
        var fg = (Brush)Application.Current.Resources[active ? "AccentBrush" : "InkPrimaryBrush"];
        button.Background = (Brush)Application.Current.Resources[active ? "AccentSoftBrush" : "SurfaceBrush"];
        button.Foreground = fg;
        if (button.Content is Microsoft.UI.Xaml.Shapes.Path path) path.Stroke = fg;
    }

    private void FillFlyoutOpening(object sender, object e)
    {
        FillCustomPanel.Visibility = Visibility.Collapsed;
        RebuildRecentSwatches(RecentFillPanel, RecentFillLabel, RecentFillColors, hex => ApplyFillColor(hex, isCustom: false));
        var card = SelectedNodes().FirstOrDefault(n => n.Kind != ElementKind.Text);
        if (card != null)
            FillColorPicker.Color = ParseHex(EffectiveFillHex(card), Color.FromArgb(255, 0xFF, 0xF0, 0xAA));
    }

    private void TextColorFlyoutOpening(object sender, object e)
    {
        TextCustomPanel.Visibility = Visibility.Collapsed;
        RebuildRecentSwatches(RecentTextPanel, RecentTextLabel, RecentTextColors, hex => ApplyTextColor(hex, isCustom: false));
        var first = SelectedNodes().FirstOrDefault();
        if (first != null)
            TextColorPicker.Color = ParseHex(EffectiveTextHex(first), Color.FromArgb(255, 0x25, 0x26, 0x34));
    }

    private void FontSizeFlyoutOpening(object sender, object e)
    {
        var first = SelectedNodes().FirstOrDefault();
        CustomFontSizeBox.Value = first != null ? EffectiveFontSize(first) : 16;
    }

    private void TransparentFillClick(object sender, RoutedEventArgs e) => ApplyFillColor(TransparentHex, isCustom: false);

    private void ToggleFillCustomClick(object sender, RoutedEventArgs e) =>
        FillCustomPanel.Visibility = FillCustomPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;

    private void ApplyFillCustomClick(object sender, RoutedEventArgs e) =>
        ApplyFillColor(ToHex(FillColorPicker.Color), isCustom: true);

    private void BorderFlyoutOpening(object sender, object e)
    {
        BorderCustomPanel.Visibility = Visibility.Collapsed;
        RebuildRecentSwatches(RecentBorderPanel, RecentBorderLabel, RecentTextColors, hex => ApplyBorderColor(hex, isCustom: false));
        var card = SelectedNodes().FirstOrDefault(n => n.Kind != ElementKind.Text);
        if (card != null)
        {
            BorderColorPicker.Color = ParseHex(EffectiveBorderHex(card), Color.FromArgb(255, 0x7B, 0x5F, 0xE7));
            var curW = EffectiveNodeStrokeWidth(card);
            foreach (Button btn in BorderWidthGrid.Children)
            {
                bool active = double.TryParse((string)btn.Tag, CultureInfo.InvariantCulture, out var w) && Math.Abs(w - curW) < 0.3;
                UpdateAlignButton(btn, active);
            }
        }
    }

    private void BorderWidthClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } ||
            !double.TryParse(tag, CultureInfo.InvariantCulture, out var width)) return;
        ApplyToSelectedNodes(n =>
        {
            if (n.Kind == ElementKind.Text) return n;
            var borderHex = EffectiveBorderHex(n);
            return string.Equals(borderHex, TransparentHex, StringComparison.OrdinalIgnoreCase)
                ? n with { StrokeWidth = width, BorderHex = "#7B5FE7" }
                : n with { StrokeWidth = width };
        });
        BorderFlyout.Hide();
    }

    private void TransparentBorderClick(object sender, RoutedEventArgs e) =>
        ApplyBorderColor(TransparentHex, isCustom: false);

    private void ToggleBorderCustomClick(object sender, RoutedEventArgs e) =>
        BorderCustomPanel.Visibility = BorderCustomPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;

    private void ApplyBorderCustomClick(object sender, RoutedEventArgs e) =>
        ApplyBorderColor(ToHex(BorderColorPicker.Color), isCustom: true);

    private void ToggleTextCustomClick(object sender, RoutedEventArgs e) =>
        TextCustomPanel.Visibility = TextCustomPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;

    private void ApplyTextCustomClick(object sender, RoutedEventArgs e) =>
        ApplyTextColor(ToHex(TextColorPicker.Color), isCustom: true);

    private void ApplyCustomFontSizeClick(object sender, RoutedEventArgs e)
    {
        if (!double.IsFinite(CustomFontSizeBox.Value)) return;
        var size = Math.Clamp(Math.Round(CustomFontSizeBox.Value), 10, 96);
        ApplyToSelectedNodes(n => n with { FontSize = size });
        FontSizeFlyout.Hide();
    }

    private void BoldClick(object sender, RoutedEventArgs e)
    {
        var nodes = SelectedNodes();
        if (nodes.Length == 0) return;
        bool nextBold = !nodes.All(n => n.Bold);
        ApplyToSelectedNodes(n => n with { Bold = nextBold });
    }

    private void TextAlignClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var align = tag switch
        {
            "Center" => CanvasTextAlign.Center,
            "Right" => CanvasTextAlign.Right,
            _ => CanvasTextAlign.Left
        };
        ApplyToSelectedNodes(n => n with { TextAlign = align });
    }

    private void TextVAlignClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var align = tag switch
        {
            "Center" => CanvasVerticalAlign.Center,
            "Bottom" => CanvasVerticalAlign.Bottom,
            _ => CanvasVerticalAlign.Top
        };
        ApplyToSelectedNodes(n => n with { TextVAlign = align });
    }
}
