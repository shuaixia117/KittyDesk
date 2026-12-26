using System.Runtime.InteropServices;
using System.Windows.Interop;
using KittyDesk.Core;

namespace KittyDesk.App.Platform;

public enum AppCommand { Show = 1, Capture, Translate, Meeting, Settings, Play, Exit }

/// <summary>一个隐藏窗口，承接全局快捷键、托盘消息和第二个实例转来的命令。</summary>
internal sealed class MessageHost : IDisposable
{
    private const int TrayMsg = 0x8001, HotkeyBase = 0x4B00;
    private static readonly uint TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
    private readonly HwndSource _src;
    private readonly uint _cmdMsg;
    private readonly Dictionary<AppCommand, Hotkey> _keys = [];
    private nint _icon; private string _tip = "";

    public event Action<AppCommand>? Command;
    public event Action? TrayMenu, TrayClick, DisplayChanged, SettingChanged, WorkAreaChanged;

    public MessageHost(string instance)
    {
        // 顶层隐藏窗口而非 message-only：需要收到 TaskbarCreated / WM_DISPLAYCHANGE 广播。
        _src = new(new HwndSourceParameters(Title(instance)) { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 });
        _cmdMsg = CmdMsg(instance);
        _src.AddHook(Hook);
    }

    public nint Handle => _src.Handle;
    private static string Title(string i) => "KittyDesk.Host." + i;
    private static uint CmdMsg(string i) => Native.RegisterWindowMessageW("KittyDesk.Cmd." + i);

    public static bool Forward(string instance, AppCommand c)
    {
        for (var i = 0; i < 30; i++)
        {
            var h = Native.FindWindowExW(0, 0, null, Title(instance));
            if (h != 0) { Native.AllowSetForegroundWindow(-1); return Native.PostMessageW(h, CmdMsg(instance), (nint)c, 0); }
            Thread.Sleep(100); // 第一个实例可能还在启动
        }
        return false;
    }

    private nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY) { handled = true; Command?.Invoke((AppCommand)((int)w - HotkeyBase)); }
        else if (msg == TrayMsg)
        {
            var e = (int)l & 0xFFFF;
            if (e == 0x205) TrayMenu?.Invoke(); else if (e == 0x202) TrayClick?.Invoke();
        }
        else if (msg == (int)_cmdMsg && Enum.IsDefined((AppCommand)(int)w)) Command?.Invoke((AppCommand)(int)w);
        else if (msg == (int)TaskbarCreated) AddTray();     // 资源管理器重启后补回图标
        else if (msg == Native.WM_DISPLAYCHANGE) DisplayChanged?.Invoke();
        else if (msg == Native.WM_SETTINGCHANGE) { SettingChanged?.Invoke(); if (w == 0x2F) WorkAreaChanged?.Invoke(); } // SPI_SETWORKAREA：任务栏挪动、改高度或自动隐藏
        return 0;
    }

    /// <summary>返回没能注册的项。单个失败不影响其他。</summary>
    public List<(AppCommand Cmd, string Key)> SetHotkeys(IEnumerable<(AppCommand, string)> keys)
    {
        ClearHotkeys();
        var bad = new List<(AppCommand, string)>();
        foreach (var (c, s) in keys)
        {
            if (string.IsNullOrWhiteSpace(s)) continue; // 留空 = 不用
            if (!Hotkey.TryParse(s, out var k) || !Native.RegisterHotKey(Handle, HotkeyBase + (int)c, k.Modifiers | 0x4000, k.VirtualKey)) bad.Add((c, s));
            else _keys[c] = k;
        }
        return bad;
    }

    public void ClearHotkeys() { foreach (var c in _keys.Keys) Native.UnregisterHotKey(Handle, HotkeyBase + (int)c); _keys.Clear(); }

    public void ShowTray(byte[] ico, string tip) { _icon = IconFrom(ico); _tip = tip; AddTray(); }
    public void SetTip(string tip) { _tip = tip; var d = Data(); Native.Shell_NotifyIconW(1, ref d); }
    private void AddTray() { var d = Data(); if (!Native.Shell_NotifyIconW(0, ref d)) Native.Shell_NotifyIconW(1, ref d); }

    private Native.NOTIFYICONDATA Data() => new()
    {
        cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(), hWnd = Handle, uID = 1, uFlags = 1 | 2 | 4, uCallbackMessage = TrayMsg,
        hIcon = _icon, szTip = _tip.Length > 120 ? _tip[..120] : _tip, szInfo = "", szInfoTitle = ""
    };

    private static nint IconFrom(byte[] ico)
    {
        // 从 .ico 里挑最接近 32px 的一张
        int n = BitConverter.ToInt16(ico, 4), best = 0, diff = 999;
        for (var i = 0; i < n; i++) { int w = ico[6 + i * 16]; if (w == 0) w = 256; if (Math.Abs(w - 32) < diff) (best, diff) = (i, Math.Abs(w - 32)); }
        int len = BitConverter.ToInt32(ico, 6 + best * 16 + 8), off = BitConverter.ToInt32(ico, 6 + best * 16 + 12);
        return Native.CreateIconFromResourceEx(ico[off..(off + len)], (uint)len, true, 0x30000, 0, 0, 0);
    }

    public void Dispose()
    {
        ClearHotkeys();
        var d = Data(); Native.Shell_NotifyIconW(2, ref d);
        if (_icon != 0) Native.DestroyIcon(_icon);
        _src.Dispose();
    }
}
