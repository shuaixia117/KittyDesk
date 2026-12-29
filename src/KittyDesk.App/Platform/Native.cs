using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KittyDesk.Core;

namespace KittyDesk.App.Platform;

internal static partial class Native
{
    public const int WM_HOTKEY = 0x312, WM_MOUSEACTIVATE = 0x21, WM_DISPLAYCHANGE = 0x7E, WM_SETTINGCHANGE = 0x1A, WM_DPICHANGED = 0x2E0;
    public static readonly nint HWND_TOPMOST = -1, HWND_MESSAGE = -3;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public readonly PxRect ToPx() => new(L, T, R - L, B - T); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biX, biY, biClrUsed, biClrImportant; }
    private delegate bool MonitorProc(nint m, nint dc, nint r, nint d);

    [DllImport("user32")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc cb, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint m, ref MONITORINFOEX i);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint m, int type, out uint x, out uint y);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int k);
    [DllImport("user32")] private static extern int GetSystemMetrics(int i);
    /// <summary>主键此刻是不是真的按着，不看消息，直接问系统。左右键对调时认右键。</summary>
    public static bool ButtonHeld => GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) < 0;
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] private static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32", SetLastError = true)] public static extern bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [DllImport("user32")] public static extern bool UnregisterHotKey(nint h, int id);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string s);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowExW(nint parent, nint after, string? cls, string? title);
    [DllImport("user32")] public static extern bool PostMessageW(nint h, uint m, nint w, nint l);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    [DllImport("dwmapi")] private static extern int DwmFlush();
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int n);
    [DllImport("user32")] private static extern nint GetDC(nint h);
    [DllImport("user32")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER bi, uint u, out nint bits, nint sec, uint off);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] private static extern bool BitBlt(nint d, int x, int y, int w, int h, nint s, int sx, int sy, uint op);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("winmm", CharSet = CharSet.Unicode)] public static extern bool PlaySoundW(string? s, nint mod, uint flags);
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIconW(uint msg, ref NOTIFYICONDATA d);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint LoadImageW(nint inst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32")] public static extern nint CreateIconFromResourceEx(byte[] b, uint n, bool icon, uint ver, int cx, int cy, uint flags);
    [DllImport("user32")] public static extern bool DestroyIcon(nint h);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public int cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }

    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var i = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfoW(m, ref i))
            {
                double s = GetDpiForMonitor(m, 0, out var dx, out _) == 0 ? dx / 96.0 : 1;
                list.Add(new(i.szDevice, i.rcMonitor.ToPx(), i.rcWork.ToPx(), s, (i.dwFlags & 1) != 0));
            }
            return true;
        }, 0);
        return list;
    }

    public static MonitorInfo MonitorAtCursor()
    {
        GetCursorPos(out var p);
        return ScreenMath.MonitorOf(new(p.X, p.Y, 1, 1), Monitors())!;
    }

    public static nint Handle(Window w) => new WindowInteropHelper(w).EnsureHandle();

    /// <summary>不进任务栏和 Alt+Tab；noActivate 时点击也不抢输入焦点。</summary>
    public static void MakeFloating(Window w, bool noActivate)
    {
        var h = Handle(w);
        SetWindowLongPtr(h, -20, GetWindowLongPtr(h, -20) | 0x80 | (noActivate ? 0x08000000 : 0));
        if (noActivate) HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) =>
        {
            if (msg != WM_MOUSEACTIVATE) return 0;
            handled = true; return 3; // MA_NOACTIVATE
        });
    }

    /// <summary>让鼠标完全穿过这个窗口。</summary>
    public static void PassThrough(Window w, bool on) { var h = Handle(w); var s = GetWindowLongPtr(h, -20); SetWindowLongPtr(h, -20, on ? s | 0x20 : s & ~0x20); }

    public static PxRect Rect(Window w) { GetWindowRect(Handle(w), out var r); return r.ToPx(); }
    /// <summary>排到另一个窗口的正后面，不移动、不激活。</summary>
    public static void Behind(Window w, Window front) => SetWindowPos(Handle(w), Handle(front), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
    /// <summary>排到另一个置顶窗口的正前面，不越过更前面的菜单和气泡。</summary>
    public static void Above(Window w, Window other) { Behind(w, other); var p = GetWindow(Handle(other), 3); SetWindowPos(Handle(w), p == 0 ? HWND_TOPMOST : p, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }
    public static void Move(Window w, int x, int y) => SetWindowPos(Handle(w), 0, x, y, 0, 0, 0x1 | 0x4 | 0x10);
    public static void Place(Window w, PxRect r) => SetWindowPos(Handle(w), HWND_TOPMOST, r.X, r.Y, r.W, r.H, 0x10);

    public static void DarkTitle(Window w, bool dark) { var v = dark ? 1 : 0; _ = DwmSetWindowAttribute(Handle(w), 20, ref v, 4); }

    public static TimeSpan IdleTime()
    {
        var i = new LASTINPUTINFO { cbSize = 8 };
        return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.dwTime)) : TimeSpan.Zero;
    }

    public static void WaitForCompositor() { _ = DwmFlush(); _ = DwmFlush(); }

    public static BitmapSource CaptureScreen(PxRect r)
    {
        nint screen = GetDC(0), mem = CreateCompatibleDC(screen), bmp = 0, old = 0;
        try
        {
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = r.W, biHeight = -r.H, biPlanes = 1, biBitCount = 32 };
            bmp = CreateDIBSection(screen, ref bi, 0, out var bits, 0, 0);
            if (bmp == 0) throw new InvalidOperationException("CreateDIBSection");
            old = SelectObject(mem, bmp);
            if (!BitBlt(mem, 0, 0, r.W, r.H, screen, r.X, r.Y, 0x00CC0020 | 0x40000000)) throw new InvalidOperationException("BitBlt");
            // Bgr32：屏幕内容不透明，避免贴到画图里出现透明洞。
            var src = BitmapSource.Create(r.W, r.H, 96, 96, PixelFormats.Bgr32, null, bits, r.W * 4 * r.H, r.W * 4);
            src.Freeze();
            return src;
        }
        finally
        {
            if (old != 0) SelectObject(mem, old);
            if (bmp != 0) DeleteObject(bmp);
            DeleteDC(mem); ReleaseDC(0, screen);
        }
    }
}
