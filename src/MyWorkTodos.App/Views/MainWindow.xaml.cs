using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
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

        void ApplyWindowSize(double scale)
        {
            var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            var width = Math.Min((int)Math.Ceiling(1300 * scale), workArea.Width);
            var height = Math.Min((int)Math.Ceiling(780 * scale), workArea.Height);
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = width;
                presenter.PreferredMinimumHeight = height;
            }
            AppWindow.Resize(new SizeInt32(width, height));
        }

        ApplyWindowSize(1.5);
        bool sized = false;
        RootFrame.Loaded += (_, _) =>
        {
            if (sized || RootFrame.XamlRoot is not { } root) return;
            sized = true;
            ApplyWindowSize(root.RasterizationScale);
        };
        RootFrame.Navigate(typeof(MainPage));
    }

    private bool _showCanvas;
    private Storyboard? _moduleSliderAnim;
    private bool _isModuleAnimating;

    private void OnModuleBarLoaded(object sender, RoutedEventArgs e) => UpdateModuleSlider(animate: false);

    private void OnModuleBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isModuleAnimating)
            UpdateModuleSlider(animate: false);
    }

    private void OnModuleTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.Controls.Button { Tag: string tag }) return;
        bool next = tag == "canvas";
        if (next == _showCanvas) return;

        var fromX = ModuleSliderTransform.X;
        var fromWidth = ModuleSlider.ActualWidth > 0 ? ModuleSlider.ActualWidth : ModuleSlider.Width;

        _showCanvas = next;
        if (_showCanvas && CanvasFrame.Content is null)
            CanvasFrame.Navigate(typeof(CanvasListPage));
        RootFrame.Visibility = _showCanvas ? Visibility.Collapsed : Visibility.Visible;
        CanvasFrame.Visibility = _showCanvas ? Visibility.Visible : Visibility.Collapsed;

        UpdateModuleTabColors();
        DispatcherQueue.TryEnqueue(() => UpdateModuleSlider(animate: true, fromX, fromWidth));
    }

    private void UpdateModuleTabColors()
    {
        var accent = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentBrush"];
        var secondary = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["InkSecondaryBrush"];

        TodoTabIcon.Foreground = TodoTabText.Foreground = _showCanvas ? secondary : accent;
        TodoTabText.FontWeight = _showCanvas ? Microsoft.UI.Text.FontWeights.Medium : Microsoft.UI.Text.FontWeights.SemiBold;

        CanvasTabIcon.Foreground = CanvasTabText.Foreground = _showCanvas ? accent : secondary;
        CanvasTabText.FontWeight = _showCanvas ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium;
    }

    private void UpdateModuleSlider(bool animate, double? fromXOverride = null, double? fromWidthOverride = null)
    {
        UpdateModuleTabColors();
        var active = _showCanvas ? CanvasTabButton : TodoTabButton;
        if (active.ActualWidth <= 0) return;

        var targetX = active.TransformToVisual(ModuleBar).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        var targetWidth = active.ActualWidth;

        if (!animate || double.IsNaN(ModuleSlider.Width) || ModuleSlider.Width <= 0)
        {
            _isModuleAnimating = false;
            _moduleSliderAnim?.Stop();
            _moduleSliderAnim = null;
            ModuleSlider.Width = targetWidth;
            ModuleSliderTransform.X = targetX;
            return;
        }

        var currentX = fromXOverride ?? ModuleSliderTransform.X;
        var currentWidth = fromWidthOverride is > 0
            ? fromWidthOverride.Value
            : (ModuleSlider.ActualWidth > 0 ? ModuleSlider.ActualWidth : targetWidth);

        _moduleSliderAnim?.Stop();
        ModuleSliderTransform.X = currentX;
        ModuleSlider.Width = currentWidth;

        var duration = new Duration(TimeSpan.FromMilliseconds(260));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var animX = new DoubleAnimation { From = currentX, To = targetX, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(animX, ModuleSliderTransform);
        Storyboard.SetTargetProperty(animX, "X");

        var animW = new DoubleAnimation
        {
            From = currentWidth, To = targetWidth, Duration = duration, EasingFunction = ease,
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(animW, ModuleSlider);
        Storyboard.SetTargetProperty(animW, "Width");

        var sb = new Storyboard();
        sb.Children.Add(animX);
        sb.Children.Add(animW);
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_moduleSliderAnim, sb)) return;
            _isModuleAnimating = false;
            _moduleSliderAnim = null;
            sb.Stop();
            ModuleSliderTransform.X = targetX;
            ModuleSlider.Width = targetWidth;
        };
        _moduleSliderAnim = sb;
        _isModuleAnimating = true;
        sb.Begin();
    }
}
