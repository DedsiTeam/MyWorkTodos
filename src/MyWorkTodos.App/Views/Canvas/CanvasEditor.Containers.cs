using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace MyWorkTodos;

internal sealed record ContainerDef(
    string Key,
    string Label,
    string Category,
    string DefaultTitle,
    double Width,
    double Height,
    string FillHex,
    string BorderHex,
    string IconData);

public sealed partial class CanvasEditor
{
    internal static readonly ContainerDef[] ContainerDefs =
    [
        // 选区、画板
        new("section", "选区", "选区与画板", "选区", 520, 340, "#F8F7FD", "#C5B9F2",
            "M2,4 H10 V8 H2 Z M2,4 H18 V16 H2 Z"),
        new("frame", "画板", "选区与画板", "画板", 640, 420, "#FFFFFF", "#D8DCE8",
            "M4,1 V19 M16,1 V19 M1,4 H19 M1,16 H19"),
        new("corkboard", "软木板", "选区与画板", "软木板", 560, 360, "#FDF6E9", "#DEC7A2",
            "M2,3 H18 V17 H2 Z M5,6 H6 M14,6 H15 M5,14 H6 M14,14 H15"),

        // 常用比例
        new("ratio_16_9", "16:9", "常用比例", "16:9 画板", 640, 360, "#FFFFFF", "#D8DCE8",
            "M1,5 H19 V15 H1 Z"),
        new("ratio_4_3", "4:3", "常用比例", "4:3 画板", 560, 420, "#FFFFFF", "#D8DCE8",
            "M2,4 H18 V16 H2 Z"),
        new("ratio_1_1", "1:1", "常用比例", "1:1 画板", 440, 440, "#FFFFFF", "#D8DCE8",
            "M4,4 H16 V16 H4 Z"),
        new("ratio_a4", "A4", "常用比例", "A4 文档", 420, 594, "#FFFFFF", "#D8DCE8",
            "M5,2 H13 L16,5 V18 H5 Z M13,2 V5 H16"),

        // 原型画板
        new("proto_phone", "Phone", "原型画板", "Phone", 260, 520, "#FFFFFF", "#CBD0DF",
            "M6,2 H14 V18 H6 Z M9,4 H11"),
        new("proto_pad", "Pad", "原型画板", "Pad", 460, 600, "#FFFFFF", "#CBD0DF",
            "M3,3 H17 V17 H3 Z M9,15 H11"),
        new("proto_web", "Web", "原型画板", "Web 页面", 680, 440, "#FFFFFF", "#CBD0DF",
            "M2,3 H18 V17 H2 Z M2,7 H18"),

        // 泳道与矩阵
        new("swimlane_h", "水平泳道", "泳道与矩阵", "水平泳道", 680, 420, "#FFFFFF", "#CFD5E4",
            "M2,3 H18 V17 H2 Z M6,3 V17 M2,8 H18 M2,13 H18"),
        new("swimlane_v", "垂直泳道", "泳道与矩阵", "垂直泳道", 680, 420, "#FFFFFF", "#CFD5E4",
            "M2,3 H18 V17 H2 Z M2,7 H18 M7,3 V17 M13,3 V17"),
        new("quadrant", "坐标轴", "泳道与矩阵", "四象限", 560, 440, "#FFFFFF", "#D8DCE8",
            "M10,2 V18 M2,10 H18 M8,4 L10,2 L12,4 M16,8 L18,10 L16,12"),
        new("matrix_2x2", "2×2 矩阵", "泳道与矩阵", "2×2 矩阵", 560, 420, "#FFFFFF", "#D8DCE8",
            "M2,3 H18 V17 H2 Z M10,3 V17 M2,10 H18"),

        // 领域驱动设计
        new("ddd_aggregate", "聚合边界", "领域边界", "聚合边界 · OrderAggregate", 560, 490, "transparent", "#B5A3F2",
            "M10,2 L17,6 V14 L10,18 L3,14 V6 Z M10,6 L14,8.3 V12.7 L10,15 L6,12.7 V8.3 Z")
    ];

    private static readonly Dictionary<string, ContainerDef> ContainerMap =
        ContainerDefs.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);

    internal static ContainerDef ResolveContainer(CanvasElement item) =>
        !string.IsNullOrWhiteSpace(item.ShapeType) && ContainerMap.TryGetValue(item.ShapeType, out var def)
            ? def
            : ContainerDefs[0];

    private int BottomZIndex() =>
        _items.Values.Where(i => i.Kind != ElementKind.Arrow).Select(i => i.ZIndex).DefaultIfEmpty(0).Min() - 1;

    private void InitContainerMenu()
    {
        ContainerFlyoutHost.Children.Clear();
        foreach (var group in ContainerDefs.GroupBy(c => c.Category))
        {
            var section = new StackPanel { Spacing = 6 };
            section.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["InkSecondaryBrush"],
                Margin = new(2, 0, 0, 0)
            });

            var items = group.ToArray();
            var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            for (int c = 0; c < 3; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int rows = (items.Length + 2) / 3;
            for (int r = 0; r < rows; r++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int i = 0; i < items.Length; i++)
            {
                var def = items[i];
                var icon = new XamlPath
                {
                    Width = 20, Height = 20,
                    Stroke = (Brush)Application.Current.Resources["InkPrimaryBrush"],
                    StrokeThickness = 1.5,
                    Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), def.IconData)
                };
                var content = new StackPanel
                {
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        icon,
                        new TextBlock { Text = def.Label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }
                    }
                };
                var btn = new Button
                {
                    Height = 54,
                    Padding = new(4),
                    CornerRadius = new(8),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                    Content = content
                };
                btn.Click += (_, _) =>
                {
                    ContainerFlyout.Hide();
                    AddContainer(def);
                };
                Grid.SetRow(btn, i / 3);
                Grid.SetColumn(btn, i % 3);
                grid.Children.Add(btn);
            }

            section.Children.Add(grid);
            ContainerFlyoutHost.Children.Add(section);
        }
    }

    private void AddContainer(ContainerDef def)
    {
        var center = World(Center);
        var id = Ulid.NewUlid().ToString();
        var item = new CanvasElement(
            id, ElementKind.Container,
            center.X - def.Width / 2d, center.Y - def.Height / 2d,
            def.Width, def.Height,
            def.DefaultTitle, 5,
            FillHex: def.FillHex,
            BorderHex: def.BorderHex,
            TextHex: "#252634",
            FontSize: 14,
            ZIndex: BottomZIndex(),
            ShapeType: def.Key);
        _selected.Clear();
        _selected.Add(id);
        Commit(new(_items) { [id] = item });
        SetTool("Select");
        Focus(FocusState.Programmatic);
    }

    private void RenderContainerVisual(Grid container, CanvasElement item, SolidColorBrush borderBrush, double strokeThickness)
    {
        container.Children.Clear();
        var def = ResolveContainer(item);
        var fillBrush = EffectiveFillBrush(item);
        var fontFamily = EffectiveFontFamily(item);
        var fontSize = EffectiveFontSize(item);
        var title = string.IsNullOrWhiteSpace(item.Text) ? def.DefaultTitle : item.Text;

        const double radius = 0;

        var outer = new Border
        {
            CornerRadius = new(radius),
            Background = fillBrush,
            BorderBrush = borderBrush,
            BorderThickness = new(strokeThickness)
        };

        var hAlign = EffectiveTextAlign(item) switch
        {
            TextAlignment.Center => HorizontalAlignment.Center,
            TextAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left
        };
        var titleWeight = item.Bold ? FontWeights.Bold : FontWeights.SemiBold;
        bool isCork = def.Key == "corkboard";
        string? ratioBadge = def.Key switch
        {
            "ratio_16_9" => "16:9",
            "ratio_4_3" => "4:3",
            "ratio_1_1" => "1:1",
            "ratio_a4" => "A4",
            _ => null
        };

        // 标题统一悬浮在容器外侧左上角（类似 Figma / BoardMix 画板），不占用容器内部空间
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Ellipse
                {
                    Width = 6, Height = 6,
                    Fill = isCork ? CachedBrush("#C9964C") : _accent,
                    VerticalAlignment = VerticalAlignment.Center
                },
                new TextBlock
                {
                    Text = title, FontFamily = fontFamily, FontSize = Math.Min(fontSize, 14),
                    FontWeight = titleWeight,
                    Foreground = isCork ? CachedBrush("#6E4E1F") : CachedBrush("#5B3FD6"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        if (ratioBadge != null)
        {
            titleRow.Children.Add(new Border
            {
                Background = CachedBrush("#FFFFFF"),
                CornerRadius = new(4),
                Padding = new(5, 0, 5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = ratioBadge, FontSize = 10, FontWeight = FontWeights.SemiBold,
                    Foreground = _accent
                }
            });
        }
        var floatingTitle = new Border
        {
            Background = CachedBrush(isCork ? "#F7ECD8" : "#F2EFFD"),
            BorderBrush = CachedBrush(isCork ? "#E5CEA6" : "#DDD6F7"),
            BorderThickness = new(1),
            CornerRadius = new(7),
            Padding = new(9, 3, 9, 4),
            HorizontalAlignment = hAlign,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform { Y = -32 },
            Child = titleRow
        };

        switch (def.Key)
        {
            case "proto_phone":
            {
                var grid = new Grid { Padding = new(12, 10, 12, 10) };
                grid.Children.Add(new Border
                {
                    Width = Math.Min(74, item.Width * 0.32), Height = 6, CornerRadius = new(3),
                    Background = CachedBrush("#D8DCE8"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
                });
                grid.Children.Add(new Border
                {
                    Width = Math.Min(92, item.Width * 0.38), Height = 4, CornerRadius = new(2),
                    Background = CachedBrush("#D8DCE8"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom
                });
                outer.Child = grid;
                break;
            }
            case "proto_pad":
            {
                var grid = new Grid { Padding = new(14, 10, 14, 10) };
                grid.Children.Add(new Ellipse
                {
                    Width = 7, Height = 7, Fill = CachedBrush("#D2D7E5"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
                });
                grid.Children.Add(new Border
                {
                    Width = Math.Min(110, item.Width * 0.28), Height = 4, CornerRadius = new(2),
                    Background = CachedBrush("#D8DCE8"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom
                });
                outer.Child = grid;
                break;
            }
            case "proto_web":
            {
                var root = new Grid();
                root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
                root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                var bar = new Border
                {
                    Background = CachedBrush("#F3F4F9"),
                    CornerRadius = new(radius, radius, 0, 0),
                    BorderBrush = CachedBrush("#E4E6F0"),
                    BorderThickness = new(0, 0, 0, 1),
                    Padding = new(14, 0, 14, 0)
                };
                var barGrid = new Grid();
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dots = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new Ellipse { Width = 9, Height = 9, Fill = CachedBrush("#F87171") },
                        new Ellipse { Width = 9, Height = 9, Fill = CachedBrush("#FBBF24") },
                        new Ellipse { Width = 9, Height = 9, Fill = CachedBrush("#34D399") }
                    }
                };
                var url = new Border
                {
                    Background = CachedBrush("#FFFFFF"),
                    BorderBrush = CachedBrush("#E4E6F0"),
                    BorderThickness = new(1),
                    CornerRadius = new(7),
                    Margin = new(16, 7, 48, 7)
                };
                Grid.SetColumn(dots, 0); Grid.SetColumn(url, 1);
                barGrid.Children.Add(dots); barGrid.Children.Add(url);
                bar.Child = barGrid;
                Grid.SetRow(bar, 0);
                root.Children.Add(bar);
                outer.Child = root;
                break;
            }
            case "swimlane_h":
            {
                var root = new Grid();
                for (int r = 0; r < 3; r++) root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                for (int r = 0; r < 3; r++)
                {
                    var lane = new Grid();
                    lane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
                    lane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var laneHead = new Border
                    {
                        Background = CachedBrush("#FAF9FD"),
                        CornerRadius = new(r == 0 ? radius : 0, 0, 0, r == 2 ? radius : 0),
                        BorderBrush = CachedBrush("#E4E6F0"),
                        BorderThickness = new(0, 0, 1, r < 2 ? 1 : 0),
                        Child = new TextBlock
                        {
                            Text = $"泳道 {r + 1}", FontSize = 12, FontWeight = FontWeights.Medium,
                            Foreground = CachedBrush("#5A6075"),
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    var laneBody = new Border
                    {
                        BorderBrush = CachedBrush("#E4E6F0"),
                        BorderThickness = new(0, 0, 0, r < 2 ? 1 : 0)
                    };
                    Grid.SetColumn(laneHead, 0); Grid.SetColumn(laneBody, 1);
                    lane.Children.Add(laneHead); lane.Children.Add(laneBody);
                    Grid.SetRow(lane, r);
                    root.Children.Add(lane);
                }
                outer.Child = root;
                break;
            }
            case "swimlane_v":
            {
                var cols = new Grid();
                for (int c = 0; c < 3; c++)
                {
                    cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var colGrid = new Grid();
                    colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
                    colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    var colHead = new Border
                    {
                        Background = CachedBrush("#FAF9FD"),
                        CornerRadius = new(c == 0 ? radius : 0, c == 2 ? radius : 0, 0, 0),
                        BorderBrush = CachedBrush("#E4E6F0"),
                        BorderThickness = new(0, 0, c < 2 ? 1 : 0, 1),
                        Child = new TextBlock
                        {
                            Text = $"泳道 {c + 1}", FontSize = 12, FontWeight = FontWeights.Medium,
                            Foreground = CachedBrush("#5A6075"),
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    var colBody = new Border
                    {
                        BorderBrush = CachedBrush("#E4E6F0"),
                        BorderThickness = new(0, 0, c < 2 ? 1 : 0, 0)
                    };
                    Grid.SetRow(colHead, 0); Grid.SetRow(colBody, 1);
                    colGrid.Children.Add(colHead); colGrid.Children.Add(colBody);
                    Grid.SetColumn(colGrid, c);
                    cols.Children.Add(colGrid);
                }
                outer.Child = cols;
                break;
            }
            case "quadrant":
            {
                var body = new Grid { Margin = new(16, 14, 16, 14) };
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                string[] qLabels = ["重要且紧急", "重要不紧急", "不重要但紧急", "不重要不紧急"];
                for (int i = 0; i < 4; i++)
                {
                    var cell = new Border
                    {
                        BorderBrush = CachedBrush("#C7BDF4"),
                        BorderThickness = new(i % 2 == 1 ? 1.5 : 0, i >= 2 ? 1.5 : 0, 0, 0),
                        Padding = new(8, 6, 8, 6),
                        Child = new TextBlock
                        {
                            Text = qLabels[i], FontSize = 11, Foreground = CachedBrush("#8B92A6"),
                            HorizontalAlignment = i % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                            VerticalAlignment = i < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom
                        }
                    };
                    Grid.SetRow(cell, i / 2); Grid.SetColumn(cell, i % 2);
                    body.Children.Add(cell);
                }
                outer.Child = body;
                break;
            }
            case "matrix_2x2":
            {
                var body = new Grid { Margin = new(12), ColumnSpacing = 8, RowSpacing = 8 };
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                (string Name, string Bg)[] cells =
                    [("象限 1", "#F2EFFD"), ("象限 2", "#EDF6FF"), ("象限 3", "#EAF9F1"), ("象限 4", "#FFF6E5")];
                for (int i = 0; i < 4; i++)
                {
                    var cell = new Border
                    {
                        Background = CachedBrush(cells[i].Bg),
                        CornerRadius = new(8),
                        Padding = new(10, 7, 10, 7),
                        Child = new TextBlock
                        {
                            Text = cells[i].Name, FontSize = 12, FontWeight = FontWeights.SemiBold,
                            Foreground = CachedBrush("#5A6075")
                        }
                    };
                    Grid.SetRow(cell, i / 2); Grid.SetColumn(cell, i % 2);
                    body.Children.Add(cell);
                }
                outer.Child = body;
                break;
            }
        }

        container.Children.Add(outer);
        container.Children.Add(floatingTitle);
    }
}
