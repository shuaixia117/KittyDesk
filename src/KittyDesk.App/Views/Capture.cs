using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using KittyDesk.App.Platform;
using KittyDesk.Core;

namespace KittyDesk.App.Views;

internal enum CaptureAction { Cancel, Copy, Pin, Save, Ocr }
internal sealed record CaptureResult(CaptureAction Action, BitmapSource? Image, PxRect Area);

/// <summary>每块屏幕一个覆盖窗口，各显示自己冻结的画面。选区按“窗口尺寸 : 位图像素”换算，不依赖缩放数值。</summary>
internal sealed class CaptureSession
{
    private readonly List<Overlay> _all = []; private readonly TaskCompletionSource<CaptureResult> _tcs = new();
    private readonly bool _ocrOnly, _allowPin;

    private CaptureSession(bool ocrOnly, bool allowPin) { _ocrOnly = ocrOnly; _allowPin = allowPin; }

    public static CaptureSession Begin(bool ocrOnly, bool allowPin)
    {
        var s = new CaptureSession(ocrOnly, allowPin);
        try
        {
            var shots = Native.Monitors().Select(m => (m, Native.CaptureScreen(m.Bounds))).ToList(); // 先全部冻结，再显示任何窗口
            foreach (var (m, img) in shots) s._all.Add(new(s, m, img));
            foreach (var o in s._all) { o.Show(); Native.Place(o, o.Monitor.Bounds); }
            var cur = Native.MonitorAtCursor();
            var first = s._all.Find(o => o.Monitor.Id == cur.Id) ?? s._all[0];
            Native.SetForegroundWindow(Native.Handle(first)); first.Activate(); Keyboard.Focus(first);
            return s;
        }
        catch { s.Finish(new(CaptureAction.Cancel, null, default)); throw; }
    }

    public Task<CaptureResult> Result => _tcs.Task;
    public void Cancel() => Finish(new(CaptureAction.Cancel, null, default));

    private void Finish(CaptureResult r)
    {
        if (_tcs.Task.IsCompleted) return;
        foreach (var o in _all) o.Close();
        _all.Clear(); _tcs.TrySetResult(r);
    }

    private sealed class Overlay : Window
    {
        public MonitorInfo Monitor { get; }
        private readonly CaptureSession _s; private readonly BitmapSource _img;
        private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(105, 25, 20, 16)) };
        private readonly Rectangle _box = new() { StrokeThickness = 1.5, Stroke = new SolidColorBrush(Color.FromRgb(242, 170, 120)), Visibility = Visibility.Collapsed };
        private readonly Border _bar, _size; private readonly TextBlock _sizeText = new() { FontSize = 12, Foreground = Brushes.White };
        private Point _a, _b; private bool _down;

        public Overlay(CaptureSession s, MonitorInfo m, BitmapSource img)
        {
            _s = s; Monitor = m; _img = img;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
            Title = "框选截图"; Cursor = Cursors.Cross; Background = Brushes.Black; WindowStartupLocation = WindowStartupLocation.Manual;
            Left = m.Bounds.X; Top = m.Bounds.Y; Width = Height = 100; Focusable = true;
            Native.MakeFloating(this, false); Ui.Inherit(this);
            var hint = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 40, 34, 30)), CornerRadius = new(9), Padding = new(14, 7, 14, 7), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 24, 0, 0), IsHitTestVisible = false,
                Child = new TextBlock { Foreground = Brushes.White, Text = s._ocrOnly ? "框住要识别的英文　·　Esc 取消" : "拖动框选　·　Enter 复制　·　Esc 取消" } };
            _size = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 40, 34, 30)), CornerRadius = new(5), Padding = new(6, 2, 6, 2), Child = _sizeText, Visibility = Visibility.Collapsed };
            var row = Ui.Row(Ui.Button("复制", () => Done(CaptureAction.Copy), "Primary"));
            if (s._allowPin) row.Children.Add(Ui.Button("贴图", () => Done(CaptureAction.Pin)));
            row.Children.Add(Ui.Button("存为 PNG", () => Done(CaptureAction.Save)));
            if (Services.Ocr.Available) row.Children.Add(Ui.Button("识别文字", () => Done(CaptureAction.Ocr)));
            row.Children.Add(Ui.Button("取消", _s.Cancel, "Ghost", new(0)));
            _bar = new Border { CornerRadius = new(11), Padding = new(7), Child = row, Visibility = Visibility.Collapsed, Cursor = Cursors.Arrow };
            _bar.SetResourceReference(Border.BackgroundProperty, "Card");
            _bar.MouseLeftButtonDown += (_, e) => e.Handled = true; _bar.MouseLeftButtonUp += (_, e) => e.Handled = true;
            var pic = new Image { Source = img, Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.NearestNeighbor);
            Content = new Grid { Children = { pic, _dim, new Canvas { Children = { _box, _size, _bar } }, hint } };
            SizeChanged += (_, _) => Draw();
            MouseLeftButtonDown += (_, e) => { foreach (var o in _s._all) if (o != this) o.Clear(); hint.Visibility = Visibility.Collapsed; _a = _b = e.GetPosition(this); _down = true; _bar.Visibility = Visibility.Collapsed; CaptureMouse(); Draw(); };
            MouseMove += (_, e) => { if (_down) { _b = e.GetPosition(this); Draw(); } };
            MouseLeftButtonUp += (_, e) => { if (!_down) return; _down = false; _b = e.GetPosition(this); ReleaseMouseCapture(); Draw(); if (!HasArea) { Clear(); return; } if (_s._ocrOnly) Done(CaptureAction.Ocr); else ShowBar(); };
            MouseRightButtonUp += (_, _) => { if (HasArea) Clear(); else _s.Cancel(); };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) _s.Cancel(); else if (e.Key == Key.Enter) (_s._all.Find(o => o.HasArea) ?? this).Done(_s._ocrOnly ? CaptureAction.Ocr : CaptureAction.Copy); };
        }

        private PxRect Px => ScreenMath.SelectionToPixels(_a.X, _a.Y, _b.X, _b.Y, ActualWidth, ActualHeight, _img.PixelWidth, _img.PixelHeight);
        private bool HasArea => !_down && Px is { W: >= 4, H: >= 4 };
        private void Clear() { _down = false; _a = _b = default; _bar.Visibility = Visibility.Collapsed; Draw(); }

        private void Draw()
        {
            var r = new Rect(_a, _b); var full = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)); var has = r.Width > 0 && r.Height > 0;
            _dim.Data = has ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r)) : full;
            _box.Visibility = _size.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (!has) return;
            Canvas.SetLeft(_box, r.X); Canvas.SetTop(_box, r.Y); _box.Width = r.Width; _box.Height = r.Height;
            _sizeText.Text = $"{Px.W} × {Px.H}"; Canvas.SetLeft(_size, r.X); Canvas.SetTop(_size, r.Y > 24 ? r.Y - 24 : r.Y + 4);
        }

        private void ShowBar()
        {
            _bar.Visibility = Visibility.Visible; _bar.Measure(new(9999, 9999)); var s = _bar.DesiredSize; var r = new Rect(_a, _b);
            Canvas.SetLeft(_bar, Math.Clamp(r.Right - s.Width, 6, Math.Max(6, ActualWidth - s.Width - 6)));
            Canvas.SetTop(_bar, r.Bottom + 8 + s.Height < ActualHeight ? r.Bottom + 8 : r.Y - 8 - s.Height > 0 ? r.Y - 8 - s.Height : r.Bottom - s.Height - 8);
        }

        private void Done(CaptureAction a)
        {
            if (!HasArea) return; var p = Px;
            // 复制出独立小图，随即放掉整屏画面。
            var crop = new WriteableBitmap(new CroppedBitmap(_img, new Int32Rect(p.X, p.Y, p.W, p.H))); crop.Freeze();
            _s.Finish(new(a, crop, new(Monitor.Bounds.X + p.X, Monitor.Bounds.Y + p.Y, p.W, p.H)));
        }
    }
}

/// <summary>钉在屏幕上的截图。拖动、滚轮缩放、双击或右上角关闭。</summary>
internal sealed class PinWindow : Window
{
    public PinWindow(BitmapSource img, PxRect at, Action<BitmapSource> copy, Action<BitmapSource> save)
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Title = "贴图";
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = 0; Width = Height = 50; Cursor = Cursors.SizeAll; Background = Brushes.White;
        Native.MakeFloating(this, true);
        var pic = new Image { Source = img, Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
        var line = new Border { BorderThickness = new(1), BorderBrush = new SolidColorBrush(Color.FromArgb(120, 169, 87, 47)), IsHitTestVisible = false };
        var x = Ui.Button("×", Close, null, new(4)); x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Padding = new(8, 1, 8, 3); x.Visibility = Visibility.Collapsed; x.ToolTip = "关闭贴图（也可以双击）"; x.Cursor = Cursors.Hand;
        Content = new Grid { Children = { pic, line, x } };
        MouseEnter += (_, _) => x.Visibility = Visibility.Visible; MouseLeave += (_, _) => x.Visibility = Visibility.Collapsed;
        double scale = 1;
        void Zoom(double k, Native.POINT c)
        {
            k = Math.Clamp(k, Math.Max(.1, 40.0 / Math.Min(img.PixelWidth, img.PixelHeight)), Math.Max(1, Math.Min(8, 8000.0 / Math.Max(img.PixelWidth, img.PixelHeight))));
            var r = Native.Rect(this); double fx = (double)(c.X - r.X) / r.W, fy = (double)(c.Y - r.Y) / r.H; scale = k;
            int w = (int)(img.PixelWidth * k), h = (int)(img.PixelHeight * k);
            Native.Place(this, new(c.X - (int)(fx * w), c.Y - (int)(fy * h), w, h)); // 以鼠标位置为中心缩放
        }
        MouseWheel += (_, e) => { Native.GetCursorPos(out var c); Zoom(scale * (e.Delta > 0 ? 1.1 : 1 / 1.1), c); };
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) Close(); };
        Ui.DragBy(this, pic);
        MouseRightButtonUp += (_, _) =>
        {
            var m = new ContextMenu(); void Add(string s, Action a) { var i = new MenuItem { Header = s }; i.Click += (_, _) => a(); m.Items.Add(i); }
            Add("恢复原始大小", () => { var r = Native.Rect(this); Zoom(1, new() { X = r.X, Y = r.Y }); }); Add("复制图片", () => copy(img)); Add("存为 PNG", () => save(img)); Add("关闭贴图", Close);
            Ui.OpenMenu(m, Native.Handle(this));
        };
        Loaded += (_, _) => Native.Place(this, at);
    }
}
