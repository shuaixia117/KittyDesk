using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using KittyDesk.App.Platform;
using KittyDesk.Core;
using Microsoft.Win32;

namespace KittyDesk.App.Views;

internal static class Ui
{
    public static bool Dark { get; private set; }

    public static void ApplyTheme()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        Dark = k?.GetValue("AppsUseLightTheme") is 0;
        void Set(string n, string light, string dark)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light)); b.Freeze();
            Application.Current.Resources[n] = b;
        }
        Set("Card", "#FFFBF5", "#2B2724"); Set("Text", "#2F2924", "#F2EAE1"); Set("TextDim", "#75695E", "#B8ABA0");
        Set("Accent", "#A9572F", "#E5A67E"); Set("OnAccent", "#FFFFFF", "#2B1D14"); Set("Soft", "#F4E9DC", "#3B3530");
        Set("Line", "#E3D5C5", "#4B433C"); Set("Field", "#FFFFFF", "#221F1C"); Set("Warn", "#8A5A00", "#F0C36A"); Set("Bad", "#B3261E", "#F2B8B5");
    }

    public static Style Style(string k) => (Style)Application.Current.Resources[k];

    public static TextBlock Text(string s, double size = 13, string? style = null, Thickness m = default) =>
        style is null ? new() { Text = s, FontSize = size, LineHeight = size * 1.6, Margin = m } : Styled(s, style, m);

    private static TextBlock Styled(string s, string style, Thickness m) { var t = new TextBlock { Text = s, Style = Style(style) }; if (m != default) t.Margin = m; return t; }

    /// <summary>窗口统一的字体和文字颜色，子元素继承。</summary>
    public static void Inherit(Window w) { w.FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; w.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Text"); }

    public static Button Button(string s, Action click, string? style = null, Thickness? m = null)
    {
        var b = new Button { Content = s, Margin = m ?? new(0, 0, 8, 0) };
        if (style is not null) b.Style = Style(style);
        b.Click += (_, _) => click();
        return b;
    }

    public static StackPanel Row(params UIElement[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in c) p.Children.Add(x); return p; }
    public static WrapPanel Wrap(params UIElement[] c) { var p = new WrapPanel(); foreach (var x in c) { if (x is FrameworkElement f) f.Margin = new(0, 0, 8, 6); p.Children.Add(x); } return p; }
    public static StackPanel Col(params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) p.Children.Add(x); return p; }

    /// <summary>暖白圆角小卡片窗口。floating=不抢焦点。</summary>
    public static Window CardShell(UIElement content, double width, bool noActivate, Thickness? pad = null)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Topmost = true, ShowActivated = !noActivate, SizeToContent = SizeToContent.WidthAndHeight,
            Title = "小猫来接班", UseLayoutRounding = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
        };
        Inherit(w); w.Content = Frame(content, width, pad);
        Native.MakeFloating(w, noActivate);
        return w;
    }

    public static Border Frame(UIElement content, double width, Thickness? pad = null)
    {
        var b = new Border { Width = width, Margin = new(10), CornerRadius = new(14), Padding = pad ?? new(16, 13, 16, 13), BorderThickness = new(1), Child = content };
        b.SetResourceReference(Border.BackgroundProperty, "Card"); b.SetResourceReference(Border.BorderBrushProperty, "Line");
        b.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = .18, Color = Color.FromRgb(70, 45, 25) };
        return b;
    }

    /// <summary>用物理像素拖动，跨不同缩放的屏幕也跟手。</summary>
    public static void DragBy(Window w, FrameworkElement handle, Action? moved = null)
    {
        var on = false; Native.POINT p0 = default; PxRect r0 = default;
        handle.MouseLeftButtonDown += (_, e) => { if (e.ClickCount > 1) return; Native.GetCursorPos(out p0); r0 = Native.Rect(w); on = handle.CaptureMouse(); };
        handle.MouseMove += (_, _) => { if (!on) return; Native.GetCursorPos(out var p); Native.Move(w, r0.X + p.X - p0.X, r0.Y + p.Y - p0.Y); moved?.Invoke(); };
        handle.MouseLeftButtonUp += (_, _) => { on = false; handle.ReleaseMouseCapture(); };
        handle.LostMouseCapture += (_, _) => on = false;
    }

    /// <summary>等布局完成后用物理像素定位。先移到目标屏，再量一次尺寸（缩放可能变了）。</summary>
    public static void PlaceWindow(Window w, PxRect anchor, Func<PxRect, int, int, PxRect, double, PxRect> place)
    {
        var m = ScreenMath.MonitorOf(anchor, Native.Monitors()); if (m is null) return;
        for (var i = 0; i < 2; i++)
        {
            w.UpdateLayout(); var r = Native.Rect(w);
            var t = place(anchor, r.W, r.H, m.Work, m.Scale); Native.Move(w, t.X, t.Y);
        }
    }

    /// <summary>菜单弹出时必须是前台窗口，否则点别处不会关。关闭后把焦点还回去。</summary>
    public static void OpenMenu(ContextMenu menu, nint host)
    {
        var prev = Native.GetForegroundWindow(); var clicked = false;
        menu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, _) => clicked = true));
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) => { if (!clicked && prev != 0) Native.SetForegroundWindow(prev); };
        Native.SetForegroundWindow(host);
        menu.IsOpen = true;
    }
}
