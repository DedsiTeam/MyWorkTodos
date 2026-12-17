using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace MyWorkTodos;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // 标题栏显示版本号（来自 csproj 的 <Version>）
        var version = typeof(MainWindow).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        if (version.Length > 0) VersionText.Text = "v" + version;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        // 标题栏默认用于拖动窗口，需将居中的选项卡区域留给鼠标点击。
        var input = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        RectInt32? previous = null;
        Modules.LayoutUpdated += (_, _) =>
        {
            if (Modules.XamlRoot is not { } root) return;

            var origin = Modules.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
            var scale = root.RasterizationScale;
            var bounds = new RectInt32((int)(origin.X * scale), (int)(origin.Y * scale),
                (int)Math.Ceiling(Modules.ActualWidth * scale), (int)Math.Ceiling(Modules.ActualHeight * scale));
            if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.Equals(previous)) return;
            input.SetRegionRects(NonClientRegionKind.Passthrough, new[] { bounds });
            previous = bounds;
        };

        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (System.IO.File.Exists(iconPath)) AppWindow.SetIcon(iconPath);

        AppWindow.Resize(new SizeInt32(1200, 800));
        RootFrame.Navigate(typeof(MainPage));
        // 保留待办页，避免切换模块时触发 Unloaded 并停止 MCP 服务。
        Modules.SelectionChanged += (_, _) =>
        {
            var showCanvas = Modules.SelectedItem == CanvasTab;
            if (showCanvas && CanvasFrame.Content is null)
                CanvasFrame.Navigate(typeof(CanvasListPage));
            RootFrame.Visibility = showCanvas ? Visibility.Collapsed : Visibility.Visible;
            CanvasFrame.Visibility = showCanvas ? Visibility.Visible : Visibility.Collapsed;
        };
    }
}
