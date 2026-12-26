using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KittyDesk.App.Platform;
using KittyDesk.App.Services;
using KittyDesk.Core;

namespace KittyDesk.App.Views;

/// <summary>猫本身：把播放器给出的帧画出来，并判断点击区。逐像素透明，透明处由系统直接穿透。</summary>
internal sealed class PetWindow : Window
{
    private const double FadeStepMs = 20;
    private readonly Image _img = new() { Stretch = Stretch.Fill, IsHitTestVisible = true };
    private readonly Canvas _letter;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render); private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly GestureRecognizer _g = new(); private readonly PetPlayer _p;
    private readonly FrameCache<BitmapSource> _cache = new(FrameCache<BitmapSource>.DefaultBudget); private readonly FrameLoader<BitmapSource> _loader;
    private readonly CrossFade _fade = new(); private BitmapSource? _to; private byte[]? _from, _toPx, _mix; private WriteableBitmap? _wb; private int _clip = -1; private bool _switching, _loading;
    private PetManifest _m; private double _height = 140; private bool _dragging, _carrying; private Native.POINT _p0; private PxRect _r0;

    public event Action<Gesture>? Gestured; public event Action? Moved, DragEnded, MenuRequested, DragStarted; public event Action<double>? ResizeRequested;
    /// <summary>动作名与帧序号，玩球时用来对上“爪子碰到球”的那一帧。</summary>
    public event Action<string, int>? FrameShown;

    public PetManifest Manifest => _m;
    public double PixelsPerCanvas => Width / _m.CanvasWidth;
    /// <summary>画布顶部的留白（逻辑像素），气泡据此贴近猫头。</summary>
    public double HeadRoom => (_m.CanvasHeight - _m.BodyHeight) * .65 * PixelsPerCanvas;
    public bool Playing { get => _p.Playing; set => _p.Playing = value; }
    public bool BellyUp => _p.BellyUp;
    public bool CanPlayBall => _p.CanPlayBall;

    public PetWindow(PetManifest m)
    {
        _m = m; _p = new(m, Now);
        _loader = new(a => Dispatcher.BeginInvoke(a, DispatcherPriority.Render));
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; Title = "小猫"; Focusable = false; UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = 0;
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        _letter = Envelope(); _letter.Visibility = Visibility.Collapsed;
        var c = new Grid(); c.Children.Add(_img); c.Children.Add(new Canvas { Children = { _letter } }); Content = c;
        Native.MakeFloating(this, true);
        _p.FrameShown += (a, i) => FrameShown?.Invoke(a, i); _p.Changed += Render;
        _loader.Loaded += (f, b) => { if (b is null) return; _cache.Put(f, b, (long)b.PixelWidth * b.PixelHeight * 4); Render(); }; // 坏帧：保留上一帧
        _timer.Tick += (_, _) => { _timer.Stop(); if (_p.NextDue <= Now()) _p.Tick(); else Render(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _timer.Stop(); _p.SetActive(IsVisible); };
        DpiChanged += (_, _) => ResetFrames();
        Closed += (_, _) => { _timer.Stop(); _loader.Dispose(); };
        MouseMove += OnMove; MouseLeftButtonDown += OnDown; MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, e) => { e.Handled = true; _g.Cancel(); MenuRequested?.Invoke(); };
        LostMouseCapture += (_, _) => { _g.Cancel(); if (_dragging) { _dragging = false; DragEnded?.Invoke(); } };
        MouseWheel += (_, e) => { if (Keyboard.Modifiers == ModifierKeys.Control || (Keyboard.GetKeyStates(Key.LeftCtrl) & KeyStates.Down) != 0) ResizeRequested?.Invoke(e.Delta > 0 ? 10 : -10); };
        Resize(_height);
    }

    private double Now() => _clock.Elapsed.TotalMilliseconds;

    public void SetManifest(PetManifest m) { _loading = true; _m = m; _p.SetManifest(m); _loading = false; Resize(_height); }

    public void Resize(double heightDip)
    {
        _height = heightDip;
        var k = heightDip / _m.BodyHeight;
        Width = _m.CanvasWidth * k; Height = _m.CanvasHeight * k;
        ResetFrames();
    }

    public void SetMood(bool dozing, bool reduced, bool carrying) { _carrying = carrying; _p.SetMood(dozing, reduced, carrying); Render(); }
    public void Rest() => _p.Rest();
    public void Sustain(string name) => _p.Sustain(name);
    public void Once(string name, Action done) => _p.Once(name, done);
    public bool Interact(string name, bool touch = true) => _p.Interact(name, touch);
    public void Preview(string name) => _p.Preview(name);
    public void RevealBelly() => _p.RevealBelly();
    public void EndBelly() => _p.EndBelly();

    // ---- 画面 ----
    /// <summary>显示尺寸或素材变了：旧帧作废，按新尺寸在后台重新解码，期间保留原画面。</summary>
    private void ResetFrames()
    {
        _cache.Clear(); _fade.Cancel(); _from = null; _switching = false; _clip = -1;
        // 按实际显示大小解码，大图素材也不多占内存。
        int w = Math.Clamp((int)Math.Ceiling(Width * VisualTreeHelper.GetDpi(this).DpiScaleX), 16, _m.CanvasWidth); var dir = _m.Dir;
        _loader.Reset(f => { try { return Decode(Path.Combine(dir, f), w); } catch (Exception e) { Log.Error("frame", e); return null; } });
        Render();
    }

    /// <summary>在后台线程运行。统一成预乘 alpha 的 32 位像素，淡化时可以直接混合。</summary>
    private static BitmapSource Decode(string path, int width)
    {
        var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
        bi.DecodePixelWidth = width; bi.UriSource = new Uri(path); bi.EndInit();
        var c = new FormatConvertedBitmap(bi, PixelFormats.Pbgra32, null, 0); int stride = c.PixelWidth * 4, n = stride * c.PixelHeight; var px = ArrayPool<byte>.Shared.Rent(n);
        try { c.CopyPixels(px, stride, 0); var b = BitmapSource.Create(c.PixelWidth, c.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, stride); b.Freeze(); return b; }
        finally { ArrayPool<byte>.Shared.Return(px); }
    }

    /// <summary>导入检查用：以显示图片的同一套解码器完整打开一次。</summary>
    public static (int W, int H) ProbeSize(string path)
    {
        using var s = File.OpenRead(path); var f = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        var row = new byte[(f.PixelWidth * f.Format.BitsPerPixel + 7) / 8]; f.CopyPixels(new(0, f.PixelHeight - 1, f.PixelWidth, 1), row, row.Length, 0); return (f.PixelWidth, f.PixelHeight);
    }

    private void Render()
    {
        if (_loading || !IsVisible) return; var act = _p.Action;
        if (_clip != _p.Serial) { _clip = _p.Serial; _cache.Clip = [.. act.Frames.Select(f => f.File)]; _switching = true; }
        _cache.Position = _p.Index;
        if (_cache.Get(act.Frames[_p.Index].File) is { } b)
        {
            if (b != _to) { if (_switching && Snapshot(b)) _fade.Begin(Now(), _p.Reduced); _to = b; _toPx = null; }
            _switching = false;
        }
        Compose(); PlaceLetter();
        // 整段动作在后台备好；静息姿态和摸头随时会用到，有空位也一并准备。
        if (_to is { } t) _loader.Request(_cache.Missing((long)t.PixelWidth * t.PixelHeight * 4, Likely())); else _loader.Request([act.Frames[_p.Index].File]);
        Arm();
    }
    private IEnumerable<string> Likely() => new[] { "idle", "petHead" }.SelectMany(a => _m.Actions[_m.Resolve(a)].Frames).Select(f => f.File);

    /// <summary>记下此刻屏幕上的画面作为淡化起点，淡化途中再次切换也不会跳。</summary>
    private bool Snapshot(BitmapSource next)
    {
        if (_p.Reduced || _img.Source is not BitmapSource s || s.PixelWidth != next.PixelWidth || s.PixelHeight != next.PixelHeight) { _fade.Cancel(); _from = null; return false; }
        var n = s.PixelWidth * s.PixelHeight * 4; if (_from?.Length != n) _from = new byte[n];
        s.CopyPixels(_from, s.PixelWidth * 4, 0); return true;
    }

    private void Compose()
    {
        if (_to is null) return; var t = _fade.Progress(Now());
        if (_from is null || t >= 1) { _from = _toPx = _mix = null; _wb = null; if (_img.Source != _to) _img.Source = _to; return; }
        int w = _to.PixelWidth, h = _to.PixelHeight, n = w * h * 4;
        if (_toPx is null) { _toPx = new byte[n]; _to.CopyPixels(_toPx, w * 4, 0); }
        if (_mix?.Length != n) _mix = new byte[n]; CrossFade.Lerp(_from, _toPx, _mix, t);
        if (_wb is null || _wb.PixelWidth != w || _wb.PixelHeight != h) _wb = new(w, h, 96, 96, PixelFormats.Pbgra32, null);
        _wb.WritePixels(new(0, 0, w, h), _mix, w * 4, 0); if (_img.Source != _wb) _img.Source = _wb;
    }

    /// <summary>只在下一次真的要变时醒来。静止、减少动态和隐藏时没有计时器在跑。</summary>
    private void Arm()
    {
        _timer.Stop(); var n = Now(); var due = _p.NextDue; if (_from is not null) due = Math.Min(due ?? double.MaxValue, n + FadeStepMs);
        if (due is not { } d) return; _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, d - n)); _timer.Start();
    }

    private void PlaceLetter()
    {
        var mouth = _p.Zones?.Mouth; var k = PixelsPerCanvas; var show = _carrying && mouth is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_letter.Visibility != show) _letter.Visibility = show;
        if (show == Visibility.Visible) { Canvas.SetLeft(_letter, mouth!.X * k - 34 * k); Canvas.SetTop(_letter, mouth.Y * k - 4 * k); if (_letter.LayoutTransform is not ScaleTransform { } x || x.ScaleX != k) _letter.LayoutTransform = new ScaleTransform(k, k); }
    }

    // ---- 鼠标 ----
    private Zone ZoneAt(Point p) => GestureRecognizer.Hit(_p.Zones, p.X / PixelsPerCanvas, p.Y / PixelsPerCanvas, BellyUp, _carrying);

    private void OnDown(object s, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this); Native.GetCursorPos(out _p0); _r0 = Native.Rect(this);
        CaptureMouse(); _g.Down(ZoneAt(p), p.X, p.Y);
    }

    private void OnMove(object s, MouseEventArgs e)
    {
        if (_dragging)
        {
            Native.GetCursorPos(out var c); Native.Move(this, _r0.X + c.X - _p0.X, _r0.Y + c.Y - _p0.Y); Moved?.Invoke(); return;
        }
        var p = e.GetPosition(this);
        switch (_g.Move(ZoneAt(p), p.X, p.Y, Environment.TickCount64))
        {
            case Gesture.Drag: _dragging = true; DragStarted?.Invoke(); break;
            case Gesture.PetHead: Gestured?.Invoke(Gesture.PetHead); break;
            case Gesture.RubBelly: Gestured?.Invoke(Gesture.RubBelly); break;
        }
    }

    private void OnUp(object s, MouseButtonEventArgs e)
    {
        var g = _g.Up(Environment.TickCount64);
        ReleaseMouseCapture();
        if (g != Gesture.None) Gestured?.Invoke(g);
    }

    private static Canvas Envelope()
    {
        var c = new Canvas { Width = 68, Height = 46, IsHitTestVisible = false };
        Brush paper = new SolidColorBrush(Color.FromRgb(255, 250, 238)), line = new SolidColorBrush(Color.FromRgb(150, 110, 80));
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry("M3 3 L65 3 L65 43 L3 43 Z"), Fill = paper, Stroke = line, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round });
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry("M3 3 L34 26 L65 3"), Stroke = line, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round });
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry("M34 33 C26 27 25 20 30 20 C33 20 34 23 34 23 C34 23 35 20 38 20 C43 20 42 27 34 33 Z"), Fill = new SolidColorBrush(Color.FromRgb(201, 106, 84)) });
        return c;
    }
    private static Geometry Geometry(string d) => System.Windows.Media.Geometry.Parse(d);
}

/// <summary>抛球。单独一个很小的透明窗口，只在玩的时候存在。</summary>
internal sealed class BallPlay
{
    private readonly PetWindow _pet; private readonly Window _w; private readonly RotateTransform _rot = new();
    private readonly PlaySession _s; private readonly DispatcherTimer _t = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly double _scale; private readonly PxRect _origin, _home; private readonly bool _nudged; private long _last; private PlayPhase _shown = PlayPhase.Done; private bool _ended;
    public event Action? Ended;

    public BallPlay(PetWindow pet)
    {
        _pet = pet; _home = Native.Rect(pet);
        var m = ScreenMath.MonitorOf(_home, Native.Monitors())!; _scale = m.Scale;
        var dir = pet.Manifest.Facing == "right" ? 1 : -1;
        // 球只在猫面前约 200 逻辑像素内活动。前面不够宽就让猫先挪一点，玩完挪回来。
        int room = (int)(210 * _scale), have = dir < 0 ? _home.X - m.Work.X : m.Work.Right - _home.Right; _origin = _home;
        if (have < room) { _origin = _home with { X = _home.X - dir * (room - Math.Max(0, have)) }; Native.Move(pet, _origin.X, _origin.Y); _nudged = true; }
        var k = pet.PixelsPerCanvas; var paw = pet.Manifest.Actions[pet.Manifest.Resolve("pounce")].Zones?.Paw;
        double pawX = paw is null ? pet.Width / 2 : (dir < 0 ? paw.X - 30 : paw.X + paw.W + 30) * k, floor = pet.Manifest.Anchor.Y > 0 ? pet.Manifest.Anchor.Y * k : pet.Height;
        var b = new Ball
        {
            Floor = floor, Top = floor - 230, X = pawX, Y = floor - 90,
            Left = dir < 0 ? -200 : pawX - 8 - Ball.Radius, Right = dir < 0 ? pawX + 8 + Ball.Radius : pet.Width + 200
        };
        b.Top = Math.Max(b.Top, (m.Work.Y - _origin.Y) / _scale);
        _s = new(b, pawX, dir, null, pet.Manifest.Actions[pet.Manifest.Resolve("pounce")].Frames.Sum(f => f.Ms) / 1000.0);
        _w = new Window
        {
            Width = Ball.Radius * 2 + 2, Height = Ball.Radius * 2 + 2, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Title = "小球", Left = -32000, Top = -32000, Content = Draw(_rot), Cursor = Cursors.Hand
        };
        Native.MakeFloating(_w, true);
        _w.MouseLeftButtonDown += (_, _) => { if (_s.Phase is PlayPhase.Watch or PlayPhase.Crouch) _s.Throw(); };
        _pet.FrameShown += OnFrame; _t.Tick += (_, _) => Tick();
    }

    public void Start() { _pet.Playing = true; Move(); _w.Show(); _s.Throw(); _last = Environment.TickCount64; _t.Start(); Sync(); }

    private void Tick()
    {
        var n = Environment.TickCount64; _s.Update((n - _last) / 1000.0); _last = n; Move(); Sync();
        if (_s.Phase == PlayPhase.Done) Stop();
    }

    private void Sync()
    {
        if (_shown == _s.Phase) return; _shown = _s.Phase;
        switch (_shown)
        {
            case PlayPhase.Watch: _pet.Sustain("watch"); break;
            case PlayPhase.Crouch: _pet.Sustain("crouch"); break;
            case PlayPhase.Pounce: _pet.Once("pounce", () => { if (!_ended) { _s.PounceEnded(); Sync(); } }); break;
        }
    }

    private void OnFrame(string a, int i)
    {
        if (_s.Phase != PlayPhase.Pounce || a != _pet.Manifest.Resolve("pounce")) return;
        var act = _pet.Manifest.Actions[a];
        if (i == Math.Min(act.ContactFrame, act.Frames.Count - 1)) _s.Contact();
    }

    private void Move()
    {
        _rot.Angle = _s.Ball.Angle;
        Native.Move(_w, _origin.X + (int)((_s.Ball.X - Ball.Radius - 1) * _scale), _origin.Y + (int)((_s.Ball.Y - Ball.Radius - 1) * _scale));
    }

    public void Stop(bool restore = true)
    {
        if (_ended) return; _ended = true;
        _t.Stop(); _pet.FrameShown -= OnFrame; _pet.Playing = false; _w.Close();
        if (_nudged && restore) Native.Move(_pet, _home.X, _home.Y);
        if (_pet.IsVisible) _pet.Rest();
        Ended?.Invoke();
    }

    private static UIElement Draw(RotateTransform r)
    {
        var g = new Grid { Width = 22, Height = 22, RenderTransform = r, RenderTransformOrigin = new(.5, .5) };
        g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromRgb(214, 108, 88)), Stroke = new SolidColorBrush(Color.FromRgb(120, 62, 50)), StrokeThickness = 1.5 });
        g.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M4 7 Q11 12 18 6 M3 13 Q11 17 19 13 M9 2 Q13 11 9 20"), Stroke = new SolidColorBrush(Color.FromRgb(250, 214, 196)), StrokeThickness = 1.5 });
        return g;
    }
}
