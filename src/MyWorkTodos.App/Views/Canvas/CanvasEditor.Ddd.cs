using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace MyWorkTodos;

internal sealed record DddNodeDef(
    string Key,
    string Label,
    string ShortLabel,
    string BadgeText,
    string BadgeGlyph,
    string AccentHex,
    string HeaderBgHex,
    string BadgeBgHex,
    string BorderHex,
    string DividerHex,
    double Width,
    double Height,
    string DefaultText,
    string IconData,
    bool IsArray = false);

public sealed partial class CanvasEditor
{
    private static readonly string[] CSharpDataTypes =
    [
        "string",
        "int",
        "long",
        "decimal",
        "double",
        "float",
        "bool",
        "Guid",
        "DateTime",
        "DateTimeOffset",
        "DateOnly",
        "TimeOnly",
        "TimeSpan",
        "byte[]",
        "enum",
        "List<string>",
        "List<int>",
        "Dictionary<string, string>",
        "object",
        "string?",
        "int?",
        "long?",
        "decimal?",
        "DateTime?",
        "Guid?"
    ];

    internal static readonly DddNodeDef[] DddDefs =
    [
        new(
            Key: "aggregate_root",
            Label: "聚合根",
            ShortLabel: "聚合根",
            BadgeText: "聚合根",
            BadgeGlyph: "★",
            AccentHex: "#6D4CE6",
            HeaderBgHex: "#F5F1FF",
            BadgeBgHex: "#EAE2FF",
            BorderHex: "#9F87F5",
            DividerHex: "#E5DCFB",
            Width: 292,
            Height: 218,
            DefaultText: "Order 订单\n+ Id: Guid // 订单ID\n+ Status: enum // 订单状态\n+ TotalAmount: decimal // 订单总额\n---\n+ Place() // 提交订单\n+ Cancel() // 取消订单",
            IconData: "M10,2 L17,6 V14 L10,18 L3,14 V6 Z M10,6.5 L11.4,9.2 L14.4,9.6 L12.2,11.6 L12.8,14.5 L10,13 L7.2,14.5 L7.8,11.6 L5.6,9.6 L8.6,9.2 Z"),
        new(
            Key: "entity_single",
            Label: "子实体（单个）",
            ShortLabel: "子实体 · 1:1",
            BadgeText: "子实体 · 1:1",
            BadgeGlyph: "◆",
            AccentHex: "#2563EB",
            HeaderBgHex: "#F0F6FF",
            BadgeBgHex: "#DBEAFE",
            BorderHex: "#7CB1F8",
            DividerHex: "#D8E7FE",
            Width: 276,
            Height: 168,
            DefaultText: "ShippingAddress 收货地址\n+ Id: Guid // 地址ID\n+ Receiver: string // 收货人\n+ Detail: string // 详细地址",
            IconData: "M3,4 H17 V16 H3 Z M3,8.5 H17 M7,12 H13"),
        new(
            Key: "entity_array",
            Label: "子实体（数组）",
            ShortLabel: "子实体[] · 1:N",
            BadgeText: "子实体[] · 1:N",
            BadgeGlyph: "❖",
            AccentHex: "#0D9488",
            HeaderBgHex: "#EFFCF9",
            BadgeBgHex: "#CCFBF1",
            BorderHex: "#5AD3C5",
            DividerHex: "#D1F5EE",
            Width: 280,
            Height: 188,
            DefaultText: "OrderItem[] 订单项\n+ Id: Guid // 明细ID\n+ ProductId: Guid // 商品ID\n+ Quantity: int // 购买数量\n+ UnitPrice: decimal // 商品单价",
            IconData: "M2,6 H14 V17 H2 Z M6,6 V3 H18 V14 H14 M2,10 H14",
            IsArray: true),
        new(
            Key: "domain_event",
            Label: "领域事件",
            ShortLabel: "领域事件",
            BadgeText: "领域事件",
            BadgeGlyph: "⚡",
            AccentHex: "#D97706",
            HeaderBgHex: "#FFF8EB",
            BadgeBgHex: "#FEF3C7",
            BorderHex: "#F4B459",
            DividerHex: "#FBE5BA",
            Width: 292,
            Height: 168,
            DefaultText: "OrderPlacedEvent\n+ OrderId: Guid // 订单ID\n+ OccurredAt: DateTime // 发生时间\n+ TotalAmount: decimal // 订单总额",
            IconData: "M11.5,2 L4.5,11 H10 L8.5,18 L15.5,9 H10 Z"),
        new(
            Key: "event_handler",
            Label: "领域事件处理器",
            ShortLabel: "事件处理器",
            BadgeText: "事件处理器",
            BadgeGlyph: "⚙",
            AccentHex: "#15803D",
            HeaderBgHex: "#EFFBF3",
            BadgeBgHex: "#DCFCE7",
            BorderHex: "#6AD392",
            DividerHex: "#D2F4DF",
            Width: 310,
            Height: 178,
            DefaultText: "OrderPlacedEventHandler\n+ Handle(OrderPlacedEvent) // 处理下单事件\n---\n+ DeductInventory() // 扣减商品库存\n+ SendNotification() // 发送下单通知",
            IconData: "M10,6.5 A3.5,3.5 0 1 1 9.99,6.5 Z M10,2 V4 M10,16 V18 M2,10 H4 M16,10 H18 M4.3,4.3 L5.8,5.8 M14.2,14.2 L15.7,15.7 M15.7,4.3 L14.2,5.8 M5.8,14.2 L4.3,15.7")
    ];

    private static readonly Dictionary<string, DddNodeDef> DddMap =
        DddDefs.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);

    internal static DddNodeDef ResolveDdd(CanvasElement item) =>
        !string.IsNullOrWhiteSpace(item.ShapeType) && DddMap.TryGetValue(item.ShapeType, out var def)
            ? def
            : DddDefs[0];

    internal static (string Title, string[] BodyLines) ParseDddText(string? raw, string fallbackTitle)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (fallbackTitle, []);
        var lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var title = string.IsNullOrWhiteSpace(lines[0]) ? fallbackTitle : lines[0].Trim();
        var body = lines.Length > 1 ? lines[1..] : [];
        return (title, body);
    }

    private void InitDddMenu()
    {
        DddFlyoutHost.Children.Clear();

        // 1. 顶部：一键生成完整领域模型模板
        var templateIcon = new XamlPath
        {
            Width = 20, Height = 20,
            Stroke = CachedBrush("#6D4CE6"),
            StrokeThickness = 1.6,
            VerticalAlignment = VerticalAlignment.Center,
            Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(
                typeof(Geometry),
                "M10,2 L17,6 V14 L10,18 L3,14 V6 Z M10,6.5 V13.5 M6.5,10 H13.5")
        };
        var templateBadge = new Border
        {
            Width = 34, Height = 34,
            CornerRadius = new(8),
            Background = CachedBrush("#EAE2FF"),
            Child = templateIcon
        };
        var templateText = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = "生成完整领域模型",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = CachedBrush("#252634")
                },
                new TextBlock
                {
                    Text = "聚合根 · 子实体(单个/数组) · 事件 · 处理器",
                    FontSize = 11,
                    Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"],
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        var templateRow = new Grid { ColumnSpacing = 10 };
        templateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        templateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(templateBadge, 0);
        Grid.SetColumn(templateText, 1);
        templateRow.Children.Add(templateBadge);
        templateRow.Children.Add(templateText);

        var templateBtn = new Button
        {
            Padding = new(10, 9, 10, 9),
            CornerRadius = new(10),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = CachedBrush("#F7F4FF"),
            BorderBrush = CachedBrush("#DDD4FB"),
            BorderThickness = new(1),
            Content = templateRow
        };
        templateBtn.Click += (_, _) =>
        {
            DddFlyout.Hide();
            AddCompleteDddModel();
        };
        DddFlyoutHost.Children.Add(templateBtn);

        // 2. 分组标题：单独添加 DDD 构件
        DddFlyoutHost.Children.Add(new TextBlock
        {
            Text = "单独添加 DDD 构件",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"],
            Margin = new(2, 2, 0, -4)
        });

        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // 6 项：5 个 DDD 卡片 + 1 个聚合边界容器
        var entries = new List<(string Label, string AccentHex, string BgHex, string IconData, Action OnClick)>();
        foreach (var def in DddDefs)
        {
            var captured = def;
            entries.Add((def.ShortLabel, def.AccentHex, def.BadgeBgHex, def.IconData, () => AddDddNode(captured)));
        }
        entries.Add((
            "聚合边界",
            "#7B5FE7",
            "#F2EFFD",
            "M2,4 H10 V8 H2 Z M2,4 H18 V16 H2 Z",
            AddDddAggregateBoundary));

        int rows = (entries.Count + 1) / 2;
        for (int r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var iconWrap = new Border
            {
                Width = 28, Height = 28,
                CornerRadius = new(7),
                Background = CachedBrush(entry.BgHex),
                Child = new XamlPath
                {
                    Width = 16, Height = 16,
                    Stretch = Stretch.Uniform,
                    Stroke = CachedBrush(entry.AccentHex),
                    StrokeThickness = 1.6,
                    Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), entry.IconData)
                }
            };
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    iconWrap,
                    new TextBlock
                    {
                        Text = entry.Label,
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }
                }
            };
            var btn = new Button
            {
                Height = 44,
                Padding = new(8, 4, 8, 4),
                CornerRadius = new(8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Content = content
            };
            btn.Click += (_, _) =>
            {
                DddFlyout.Hide();
                entry.OnClick();
            };
            Grid.SetRow(btn, i / 2);
            Grid.SetColumn(btn, i % 2);
            grid.Children.Add(btn);
        }

        DddFlyoutHost.Children.Add(grid);
    }

    private CanvasElement CreateDddElement(DddNodeDef def, double x, double y, int zIndex, string? customText = null) =>
        new(
            Ulid.NewUlid().ToString(),
            ElementKind.Ddd,
            x, y,
            def.Width, def.Height,
            customText ?? def.DefaultText,
            5,
            FillHex: "#FFFFFF",
            TextHex: "#252634",
            FontSize: 14,
            ZIndex: zIndex,
            StrokeWidth: 1.5,
            ShapeType: def.Key,
            BorderHex: def.BorderHex);

    private void AddDddNode(DddNodeDef def)
    {
        var center = World(Center);
        var item = CreateDddElement(def, center.X - def.Width / 2d, center.Y - def.Height / 2d, NextZIndex());
        _selected.Clear();
        _selected.Add(item.Id);
        Commit(new(_items) { [item.Id] = item });
        SetTool("Select");
        Focus(FocusState.Programmatic);
    }

    private void AddDddAggregateBoundary()
    {
        if (ContainerMap.TryGetValue("ddd_aggregate", out var def))
            AddContainer(def);
    }

    private void AddCompleteDddModel()
    {
        var center = World(Center);
        var next = new Dictionary<string, CanvasElement>(_items);

        var rootDef = DddMap["aggregate_root"];
        var singleDef = DddMap["entity_single"];
        var arrayDef = DddMap["entity_array"];
        var eventDef = DddMap["domain_event"];
        var handlerDef = DddMap["event_handler"];

        // 整体画幅约 1490 × 520，预留充足水平间距让虚线箭头与标签清晰展示
        const double aggW = 620;
        const double aggH = 520;
        const double gapEvent = 120;
        const double gapHandler = 148;
        double totalW = aggW + gapEvent + eventDef.Width + gapHandler + handlerDef.Width;
        const double totalH = aggH;
        double originX = center.X - totalW / 2d;
        double originY = center.Y - totalH / 2d;

        // 1. 聚合边界容器（置于底层，拖动它时内部聚合根与子实体会跟随移动）
        var aggId = Ulid.NewUlid().ToString();
        var aggDef = ContainerMap["ddd_aggregate"];
        next[aggId] = new CanvasElement(
            aggId, ElementKind.Container,
            originX, originY, aggW, aggH,
            aggDef.DefaultTitle, 5,
            FillHex: aggDef.FillHex,
            BorderHex: aggDef.BorderHex,
            TextHex: "#252634",
            FontSize: 14,
            ZIndex: BottomZIndex(),
            StrokeWidth: 1.5,
            ShapeType: aggDef.Key);

        int z = NextZIndex();

        // 2. 聚合根（聚合边界内中上）
        var rootEl = CreateDddElement(
            rootDef,
            originX + (aggW - rootDef.Width) / 2d,
            originY + 24,
            z++);
        next[rootEl.Id] = rootEl;

        // 3. 子实体（单个 1:1，聚合边界内左下）
        var singleEl = CreateDddElement(
            singleDef,
            originX + 24,
            originY + 296,
            z++);
        next[singleEl.Id] = singleEl;

        // 4. 子实体（数组 1:N，聚合边界内右下）
        var arrayEl = CreateDddElement(
            arrayDef,
            originX + aggW - arrayDef.Width - 24,
            originY + 294,
            z++);
        next[arrayEl.Id] = arrayEl;

        // 5. 领域事件（聚合边界右侧，留足间距展示「发布事件」虚线箭头）
        var eventEl = CreateDddElement(
            eventDef,
            originX + aggW + gapEvent,
            originY + 46,
            z++);
        next[eventEl.Id] = eventEl;

        // 6. 领域事件处理器（领域事件右侧，留足间距展示「订阅处理」虚线箭头）
        var handlerEl = CreateDddElement(
            handlerDef,
            eventEl.X + eventEl.Width + gapHandler,
            originY + 40,
            z++);
        next[handlerEl.Id] = handlerEl;

        // 7. 关系连线
        void AddArrow(string fromId, string toId, string label, string colorHex, bool dashed = false)
        {
            var arrowId = Ulid.NewUlid().ToString();
            next[arrowId] = new CanvasElement(
                arrowId, ElementKind.Arrow,
                0, 0, 0, 0,
                label, 0,
                From: fromId, To: toId,
                TextHex: colorHex,
                StrokeWidth: 2,
                Dashed: dashed);
        }

        AddArrow(rootEl.Id, singleEl.Id, "1 : 1", "#2563EB", dashed: false);
        AddArrow(rootEl.Id, arrayEl.Id, "1 : N []", "#0D9488", dashed: false);
        AddArrow(rootEl.Id, eventEl.Id, "发布事件", "#D97706", dashed: true);
        AddArrow(eventEl.Id, handlerEl.Id, "订阅处理", "#15803D", dashed: true);

        // 生成后默认选中聚合根，方便直接双击或按 F2 编辑字段
        _selected.Clear();
        _selected.Add(rootEl.Id);
        Commit(next);
        SetTool("Select");
        Focus(FocusState.Programmatic);
    }

    private static (string Title, List<(string Name, string Type, string Comment)> Fields, List<(string Name, string Comment)> Methods) ParseDddStructured(string? raw, string fallbackTitle)
    {
        var (title, bodyLines) = ParseDddText(raw, fallbackTitle);
        var fields = new List<(string Name, string Type, string Comment)>();
        var methods = new List<(string Name, string Comment)>();
        bool inMethods = false;

        foreach (var line in bodyLines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed is "---" or "———")
            {
                inMethods = true;
                continue;
            }

            // 去掉开头的 + / - / # 可见性前缀
            var content = trimmed;
            if (content.Length >= 2 && (content[0] is '+' or '-' or '#') && char.IsWhiteSpace(content[1]))
                content = content[2..].Trim();

            string comment = "";
            int commentIdx = content.IndexOf("//", StringComparison.Ordinal);
            if (commentIdx >= 0)
            {
                comment = content[(commentIdx + 2)..].Trim();
                content = content[..commentIdx].Trim();
            }

            if (inMethods || (content.Contains('(') && content.EndsWith(')')))
            {
                methods.Add((content, comment));
            }
            else
            {
                int colon = content.IndexOf(':');
                if (colon >= 0)
                    fields.Add((content[..colon].Trim(), content[(colon + 1)..].Trim(), comment));
                else
                    fields.Add((content, "", comment));
            }
        }
        return (title, fields, methods);
    }

    private static string FormatDddText(string title, List<(string Name, string Type, string Comment)> fields, List<(string Name, string Comment)> methods)
    {
        var lines = new List<string> { title.Trim() };
        foreach (var (name, type, comment) in fields)
        {
            var n = name.Trim();
            var t = type.Trim();
            var c = comment.Trim();
            if (n.Length == 0 && t.Length == 0 && c.Length == 0) continue;
            var main = t.Length > 0 ? $"+ {n}: {t}" : $"+ {n}";
            lines.Add(c.Length > 0 ? $"{main} // {c}" : main);
        }
        if (methods.Any(m => !string.IsNullOrWhiteSpace(m.Name) || !string.IsNullOrWhiteSpace(m.Comment)))
        {
            if (lines.Count > 1) lines.Add("---");
            foreach (var (name, comment) in methods)
            {
                var tm = name.Trim();
                var tc = comment.Trim();
                if (tm.Length == 0 && tc.Length == 0) continue;
                var main = tm.StartsWith('+') || tm.StartsWith('-') || tm.StartsWith('#') ? tm : $"+ {tm}";
                lines.Add(tc.Length > 0 ? $"{main} // {tc}" : main);
            }
        }
        return string.Join('\n', lines);
    }

    private static double EstimateDddHeight(CanvasElement item, string text)
    {
        var (_, bodyLines) = ParseDddText(text, "");
        var fontSize = EffectiveFontSize(item);
        var bodyLineH = Math.Max(11, fontSize - 1.5) * 1.4 + 3;
        double headerH = 66 + Math.Max(0, fontSize - 14) * 1.5;
        double bodyH = 22;
        foreach (var line in bodyLines)
        {
            var trimmed = line.Trim();
            if (trimmed is "---" or "———") bodyH += 10;
            else if (trimmed.Length > 0) bodyH += bodyLineH;
        }
        return Math.Max(124, Math.Ceiling(headerH + bodyH));
    }

    private async Task EditDddAsync(CanvasElement item)
    {
        if (_editing || item.Locked) return;
        _editing = true;
        try
        {
            var currentDef = ResolveDdd(item);
            var (initTitle, initFields, initMethods) = ParseDddStructured(item.Text, currentDef.Label);

            var roleCombo = new ComboBox
            {
                Header = "角色类型",
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            foreach (var d in DddDefs)
                roleCombo.Items.Add(new ComboBoxItem { Content = $"{d.BadgeGlyph}  {d.Label}", Tag = d.Key });
            roleCombo.SelectedIndex = Math.Max(0, Array.FindIndex(DddDefs, d => d.Key == currentDef.Key));

            var titleBox = new TextBox
            {
                Header = "名称",
                Text = initTitle,
                PlaceholderText = "例如：Order 订单",
                MaxLength = 120
            };

            // 字段列表编辑区（三列：字段名 | 数据类型(C#下拉可编辑) | 中文注释）
            var fieldColHeader = new Grid { ColumnSpacing = 6, Margin = new(2, 0, 36, -2) };
            fieldColHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
            fieldColHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            fieldColHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            var colBrush = (Brush)Application.Current.Resources["InkSecondaryBrush"];
            var hName = new TextBlock { Text = "字段", FontSize = 11, Foreground = colBrush };
            var hType = new TextBlock { Text = "属性类型 (C#)", FontSize = 11, Foreground = colBrush };
            var hComment = new TextBlock { Text = "中文注释", FontSize = 11, Foreground = colBrush };
            Grid.SetColumn(hName, 0);
            Grid.SetColumn(hType, 1);
            Grid.SetColumn(hComment, 2);
            fieldColHeader.Children.Add(hName);
            fieldColHeader.Children.Add(hType);
            fieldColHeader.Children.Add(hComment);

            var fieldsPanel = new StackPanel { Spacing = 6 };
            var fieldRows = new List<(Grid Row, TextBox NameBox, ComboBox TypeCombo, TextBox CommentBox)>();

            void AddFieldRow(string name = "", string type = "", string comment = "", bool focus = false)
            {
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var nameBox = new TextBox { Text = name, PlaceholderText = "如 Id", MaxLength = 80 };
                var typeCombo = new ComboBox
                {
                    IsEditable = true,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    PlaceholderText = "选择或输入类型",
                    ItemsSource = CSharpDataTypes
                };
                if (!string.IsNullOrWhiteSpace(type))
                {
                    if (CSharpDataTypes.Contains(type))
                        typeCombo.SelectedItem = type;
                    else
                        typeCombo.Text = type;
                }
                var commentBox = new TextBox { Text = comment, PlaceholderText = "中文注释", MaxLength = 120 };
                var delBtn = new Button
                {
                    Width = 30, Height = 30, Padding = new(0),
                    CornerRadius = new(6),
                    Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                    Content = new FontIcon { Glyph = "\uE711", FontSize = 11 }
                };
                ToolTipService.SetToolTip(delBtn, "删除字段");

                var entry = (row, nameBox, typeCombo, commentBox);
                delBtn.Click += (_, _) =>
                {
                    fieldRows.Remove(entry);
                    fieldsPanel.Children.Remove(row);
                };

                Grid.SetColumn(nameBox, 0);
                Grid.SetColumn(typeCombo, 1);
                Grid.SetColumn(commentBox, 2);
                Grid.SetColumn(delBtn, 3);
                row.Children.Add(nameBox);
                row.Children.Add(typeCombo);
                row.Children.Add(commentBox);
                row.Children.Add(delBtn);
                fieldRows.Add(entry);
                fieldsPanel.Children.Add(row);
                if (focus) nameBox.Focus(FocusState.Programmatic);
            }

            foreach (var (n, t, c) in initFields) AddFieldRow(n, t, c);
            if (fieldRows.Count == 0) AddFieldRow();

            var addFieldBtn = new Button
            {
                Content = "+ 添加字段",
                Height = 28, Padding = new(10, 0, 10, 0),
                FontSize = 12, CornerRadius = new(6),
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
            };
            addFieldBtn.Click += (_, _) => AddFieldRow(focus: true);

            var fieldHeader = new Grid();
            fieldHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fieldHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var fieldHeaderText = new TextBlock
            {
                Text = "字段 / 属性",
                FontSize = 13, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(fieldHeaderText, 0);
            Grid.SetColumn(addFieldBtn, 1);
            fieldHeader.Children.Add(fieldHeaderText);
            fieldHeader.Children.Add(addFieldBtn);

            // 方法 / 行为列表编辑区（两列：方法名称 | 中文注释）
            var methodColHeader = new Grid { ColumnSpacing = 6, Margin = new(2, 0, 36, -2) };
            methodColHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            methodColHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
            var hmName = new TextBlock { Text = "方法名称", FontSize = 11, Foreground = colBrush };
            var hmComment = new TextBlock { Text = "中文注释", FontSize = 11, Foreground = colBrush };
            Grid.SetColumn(hmName, 0);
            Grid.SetColumn(hmComment, 1);
            methodColHeader.Children.Add(hmName);
            methodColHeader.Children.Add(hmComment);

            var methodsPanel = new StackPanel { Spacing = 6 };
            var methodRows = new List<(Grid Row, TextBox MethodBox, TextBox CommentBox)>();

            void AddMethodRow(string method = "", string comment = "", bool focus = false)
            {
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var methodBox = new TextBox { Text = method, PlaceholderText = "如 Place()", MaxLength = 120 };
                var commentBox = new TextBox { Text = comment, PlaceholderText = "中文注释", MaxLength = 120 };
                var delBtn = new Button
                {
                    Width = 30, Height = 30, Padding = new(0),
                    CornerRadius = new(6),
                    Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                    Content = new FontIcon { Glyph = "\uE711", FontSize = 11 }
                };
                ToolTipService.SetToolTip(delBtn, "删除方法");

                var entry = (row, methodBox, commentBox);
                delBtn.Click += (_, _) =>
                {
                    methodRows.Remove(entry);
                    methodsPanel.Children.Remove(row);
                };

                Grid.SetColumn(methodBox, 0);
                Grid.SetColumn(commentBox, 1);
                Grid.SetColumn(delBtn, 2);
                row.Children.Add(methodBox);
                row.Children.Add(commentBox);
                row.Children.Add(delBtn);
                methodRows.Add(entry);
                methodsPanel.Children.Add(row);
                if (focus) methodBox.Focus(FocusState.Programmatic);
            }

            foreach (var (m, c) in initMethods) AddMethodRow(m, c);

            var addMethodBtn = new Button
            {
                Content = "+ 添加方法",
                Height = 28, Padding = new(10, 0, 10, 0),
                FontSize = 12, CornerRadius = new(6),
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
            };
            addMethodBtn.Click += (_, _) => AddMethodRow(focus: true);

            var methodHeader = new Grid();
            methodHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            methodHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var methodHeaderText = new TextBlock
            {
                Text = "方法 / 行为",
                FontSize = 13, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(methodHeaderText, 0);
            Grid.SetColumn(addMethodBtn, 1);
            methodHeader.Children.Add(methodHeaderText);
            methodHeader.Children.Add(addMethodBtn);

            var form = new StackPanel
            {
                Spacing = 10,
                Width = 540,
                Children =
                {
                    roleCombo,
                    titleBox,
                    fieldHeader,
                    fieldColHeader,
                    fieldsPanel,
                    methodHeader,
                    methodColHeader,
                    methodsPanel
                }
            };
            var scroller = new ScrollViewer
            {
                MaxHeight = 460,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = form
            };

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = $"编辑{currentDef.Label}",
                Content = scroller,
                PrimaryButtonText = "保存",
                CloseButtonText = "取消"
            };
            dialog.Resources["ContentDialogMaxWidth"] = 640d;

            void Validate() => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(titleBox.Text);
            titleBox.TextChanged += (_, _) => Validate();
            Validate();

            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            var newKey = (roleCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? currentDef.Key;
            var newDef = DddMap.TryGetValue(newKey, out var ddd) ? ddd : currentDef;
            var newFields = fieldRows.Select(r =>
            {
                var t = !string.IsNullOrWhiteSpace(r.TypeCombo.Text)
                    ? r.TypeCombo.Text
                    : (r.TypeCombo.SelectedItem as string ?? "");
                return (r.NameBox.Text, t, r.CommentBox.Text);
            }).ToList();
            var newMethods = methodRows.Select(r => (r.MethodBox.Text, r.CommentBox.Text)).ToList();
            var newText = FormatDddText(titleBox.Text, newFields, newMethods);

            // 若边框仍是原角色默认色，切换角色时同步切换为新角色的默认边框色
            var nextBorder = string.Equals(item.BorderHex, currentDef.BorderHex, StringComparison.OrdinalIgnoreCase)
                ? newDef.BorderHex
                : item.BorderHex;
            var neededHeight = EstimateDddHeight(item, newText);
            var nextHeight = Math.Max(item.Height, neededHeight);

            var updated = item with
            {
                Text = newText,
                ShapeType = newDef.Key,
                BorderHex = nextBorder,
                Height = nextHeight
            };
            if (updated == item) return;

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

    private void RenderDddCardVisual(Grid container, CanvasElement item, SolidColorBrush borderBrush, double strokeThickness)
    {
        container.Children.Clear();
        var def = ResolveDdd(item);
        var (title, bodyLines) = ParseDddText(item.Text, def.Label);
        var fillBrush = EffectiveFillBrush(item);
        var fontFamily = EffectiveFontFamily(item);
        var fontSize = EffectiveFontSize(item);
        var textBrush = EffectiveTextBrush(item);
        var hAlign = EffectiveTextAlign(item);

        // 数组类型子实体（1:N）在底层叠加一层微偏移卡片轮廓，直观体现集合/数组语义
        if (def.IsArray)
        {
            container.Children.Add(new Border
            {
                CornerRadius = new(10),
                Background = CachedBrush(def.HeaderBgHex),
                BorderBrush = CachedBrush(def.BorderHex),
                BorderThickness = new(1),
                Margin = new(5, 5, -5, -5),
                Opacity = 0.72
            });
        }

        var badgeText = new TextBlock
        {
            Text = $"{def.BadgeGlyph}  {def.BadgeText}",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = CachedBrush(def.AccentHex),
            VerticalAlignment = VerticalAlignment.Center
        };
        var badge = new Border
        {
            Background = CachedBrush(def.BadgeBgHex),
            CornerRadius = new(6),
            Padding = new(7, 2, 7, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = badgeText
        };

        var titleBlock = new TextBlock
        {
            Text = title,
            FontFamily = fontFamily,
            FontSize = Math.Max(13, fontSize + 1),
            FontWeight = FontWeights.SemiBold,
            Foreground = CachedBrush("#18181B"),
            TextAlignment = hAlign,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var headerStack = new StackPanel
        {
            Spacing = 5,
            Children = { badge, titleBlock }
        };
        var header = new Border
        {
            Background = CachedBrush(def.HeaderBgHex),
            Padding = new(12, 8, 12, 8),
            Child = headerStack
        };

        var divider = new Rectangle
        {
            Height = 1,
            Fill = CachedBrush(def.DividerHex)
        };

        var bodyStack = new StackPanel
        {
            Spacing = 3,
            Padding = new(12, 8, 12, 10)
        };
        var bodyFontSize = Math.Max(11, fontSize - 1.5);
        var bodyWeight = item.Bold ? FontWeights.Bold : FontWeights.Normal;
        foreach (var rawLine in bodyLines)
        {
            var trimmed = rawLine.Trim();
            if (trimmed is "---" or "———")
            {
                bodyStack.Children.Add(new Rectangle
                {
                    Height = 1,
                    Fill = CachedBrush("#ECEEF5"),
                    Margin = new(0, 4, 0, 4)
                });
            }
            else if (trimmed.Length > 0)
            {
                var lineBlock = new TextBlock
                {
                    FontFamily = fontFamily,
                    FontSize = bodyFontSize,
                    FontWeight = bodyWeight,
                    Foreground = textBrush,
                    TextAlignment = hAlign,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = bodyFontSize * 1.4
                };
                int commentIdx = rawLine.IndexOf("//", StringComparison.Ordinal);
                if (commentIdx >= 0)
                {
                    var mainPart = rawLine[..commentIdx].TrimEnd();
                    var commentPart = rawLine[commentIdx..];
                    lineBlock.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = mainPart });
                    lineBlock.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
                    {
                        Text = "  " + commentPart,
                        Foreground = CachedBrush("#7A8196"),
                        FontWeight = FontWeights.Normal
                    });
                }
                else
                {
                    lineBlock.Text = rawLine;
                }
                bodyStack.Children.Add(lineBlock);
            }
        }

        var cardLayout = new Grid();
        cardLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(header, 0);
        Grid.SetRow(divider, 1);
        Grid.SetRow(bodyStack, 2);
        cardLayout.Children.Add(header);
        cardLayout.Children.Add(divider);
        cardLayout.Children.Add(bodyStack);

        var cardBorder = new Border
        {
            CornerRadius = new(10),
            Background = fillBrush,
            BorderBrush = borderBrush,
            BorderThickness = new(strokeThickness),
            Child = cardLayout
        };

        container.Children.Add(cardBorder);
    }
}
