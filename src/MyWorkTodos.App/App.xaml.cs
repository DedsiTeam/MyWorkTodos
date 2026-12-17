using Microsoft.UI.Xaml;

namespace MyWorkTodos;

public partial class App : Application
{
    /// <summary>主窗口，供文件选择器等需要窗口句柄的 API 使用。</summary>
    public static Window? MainWindow { get; private set; }

    private Mutex? _singleInstance;
    private EventWaitHandle? _showSignal;
    private TrayIcon? _tray;
    private bool _exiting;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 单实例：已有实例在运行（可能挂在托盘）时，通知它显示窗口，然后退出自己
        _singleInstance = new Mutex(true, @"Local\MyWorkTodos.SingleInstance", out var isFirst);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MyWorkTodos.ShowWindow");
        if (!isFirst)
        {
            _showSignal.Set();
            Environment.Exit(0);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;

        // 点关闭按钮：隐藏到托盘继续运行（MCP 服务也保持不变）
        window.AppWindow.Closing += (_, e) =>
        {
            if (_exiting) return;
            e.Cancel = true;
            window.AppWindow.Hide();
        };

        _tray = new TrayIcon(
            WinRT.Interop.WindowNative.GetWindowHandle(window),
            showWindow: () => window.DispatcherQueue.TryEnqueue(ShowMainWindow),
            exitApp: () => window.DispatcherQueue.TryEnqueue(ExitApp));

        // 监听「再次启动」的唤醒信号
        var waiter = new Thread(() =>
        {
            while (!_exiting)
            {
                if (_showSignal.WaitOne(500))
                    window.DispatcherQueue.TryEnqueue(ShowMainWindow);
            }
        }) { IsBackground = true };
        waiter.Start();

        window.Activate();
    }

    private void ShowMainWindow()
    {
        if (MainWindow is not { } window) return;
        window.AppWindow.Show();
        if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p &&
            p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
            p.Restore();
        window.Activate();
    }

    private void ExitApp()
    {
        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        MainWindow?.Close();   // 触发页面 Unloaded，停止 MCP 服务
        Exit();
    }
}
