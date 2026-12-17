using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MyWorkTodos;

/// <summary>
/// 系统托盘图标（纯 Win32 实现）：左键显示主窗口，右键菜单提供「显示 / 退出」。
/// 通过子类化主窗口的 WndProc 接收托盘消息。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint WM_APP_TRAY = 0x8000 + 1;   // WM_APP + 1
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint NIM_ADD = 0, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private const uint MF_STRING = 0, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100;
    private const int CmdShow = 1, CmdExit = 2;

    private readonly IntPtr _hwnd;
    private readonly Action _showWindow;
    private readonly Action _exitApp;
    private readonly SubclassProc _proc;
    private readonly uint _taskbarCreated;
    private IntPtr _hIcon;
    private bool _added;

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

    public TrayIcon(IntPtr hwnd, Action showWindow, Action exitApp)
    {
        _hwnd = hwnd;
        _showWindow = showWindow;
        _exitApp = exitApp;
        _hIcon = CreateIcon();
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        _proc = WndProc;
        SetWindowSubclass(_hwnd, _proc, (UIntPtr)1, UIntPtr.Zero);
        AddIcon();
    }

    private void AddIcon()
    {
        var data = new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_APP_TRAY,
            hIcon = _hIcon,
            szTip = "MyWorkTodos",
        };
        _added = Shell_NotifyIconW(NIM_ADD, ref data);
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        if (msg == WM_APP_TRAY)
        {
            var mouse = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouse == WM_LBUTTONUP) _showWindow();
            else if (mouse == WM_RBUTTONUP) ShowMenu();
            return IntPtr.Zero;
        }

        // 资源管理器重启后托盘图标会丢失，需要重新添加
        if (_taskbarCreated != 0 && msg == _taskbarCreated) AddIcon();

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenuW(menu, MF_STRING, CmdShow, "显示主窗口");
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        AppendMenuW(menu, MF_STRING, CmdExit, "退出");

        GetCursorPos(out var pt);
        SetForegroundWindow(_hwnd);   // 否则点击菜单外部时菜单不会自动关闭
        var cmd = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        PostMessageW(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);

        if (cmd == CmdShow) _showWindow();
        else if (cmd == CmdExit) _exitApp();
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = new NOTIFYICONDATA { cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1 };
            Shell_NotifyIconW(NIM_DELETE, ref data);
            _added = false;
        }
        RemoveWindowSubclass(_hwnd, _proc, (UIntPtr)1);
        if (_hIcon != IntPtr.Zero) { DestroyIcon(_hIcon); _hIcon = IntPtr.Zero; }
    }

    /// <summary>程序内绘制图标：主题紫色圆角方块 + 白色对勾。</summary>
    private static IntPtr CreateIcon()
    {
        // 优先使用 Assets\app.ico（按系统托盘尺寸取最接近的一张）
        var icoPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (System.IO.File.Exists(icoPath))
        {
            try
            {
                var px = GetSystemMetrics(49 /* SM_CXSMICON */);
                using var ico = new Icon(icoPath, new System.Drawing.Size(px, px));
                return CopyIcon(ico.Handle);
            }
            catch { /* 回退到程序内绘制 */ }
        }

        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var path = new GraphicsPath();
            const int d = 16;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(size - d - 1, 0, d, d, 270, 90);
            path.AddArc(size - d - 1, size - d - 1, d, d, 0, 90);
            path.AddArc(0, size - d - 1, d, d, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(0x46, 0x47, 0xAE));
            g.FillPath(fill, path);

            using var pen = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(8, 16.5f), new PointF(14, 22.5f), new PointF(24, 10) });
        }
        return bmp.GetHicon();
    }

    // ---------- Win32 ----------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATA data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr menu, uint flags, nuint id, string? text);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr CopyIcon(IntPtr icon);
}
