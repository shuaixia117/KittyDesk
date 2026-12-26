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

/// <summary>猫本身：播放清单里的动作、判断点击区。逐像素透明，透明处由系统直接穿透。</summary>
internal sealed class PetWindow : Window
{
    private const int CacheLimit = 60;
    private readonly Image _img = new() { Stretch = Stretch.Fill, IsHitTestVisible = true };
    private readonly Canvas _letter;
    private readonly DispatcherTimer _frame = new(DispatcherPriority.Render), _ambient = new(), _belly = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly Dictionary<string, BitmapSource> _cache = []; private readonly LinkedList<string> _lru = new();
    private readonly GestureRecognizer _g = new(); private readonly Random _rng = new();
    private PetManifest _m; private PetAction _act = new(); private int _i; private Action? _done;
    private double _height = 140; private bool _dragging; private Native.POINT _p0; private PxRect _r0;
    private bool _bellyUp, _carrying, _dozing, _reduced;

    public event Action<Gesture>? Gestured; public event Action? Moved, DragEnded, MenuRequested, DragStarted; public event Action<double>? ResizeRequested;
    /// <summary>动作名与帧序号，玩球时用来对上“爪子碰到球”的那一帧。</summary>
    public event Action<string, int>? FrameShown;

    public string Current { get; private set; } = "idle";
    public PetManifest Manifest => _m;
    public double PixelsPerCanvas => Width / _m.CanvasWidth;
    /// <summary>画布顶部的留白（逻辑像素），气泡据此贴近猫头。</summary>
    public double HeadRoom => (_m.CanvasHeight - _m.BodyHeight) * .65 * PixelsPerCanvas;
    public bool Playing { get; set; }
    public bool BellyUp => _bellyUp;

    public PetWindow(PetManifest m)
    {
        _m = m;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; Title = "小猫"; Focusable = false; UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = 0;
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        _letter = Envelope(); _letter.Visibility = Visibility.Collapsed;
        var c = new Grid(); c.Children.Add(_img); c.Children.Add(new Canvas { Children = { _letter } }); Content = c;
        Native.MakeFloating(this, true);
        _frame.Tick += (_, _) => Advance();
        _ambient.Tick += (_, _) => Ambient();
        _belly.Tick += (_, _) => { if (_bellyUp && Current == _m.Resolve("belly")) EndBelly(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Rest(); else StopAll(); };
        DpiChanged += (_, _) => { ClearCache(); ShowFrame(); };
        MouseMove += OnMove; MouseLeftButtonDown += OnDown; MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, e) => { e.Handled = true; _g.Cancel(); MenuRequested?.Invoke(); };
        LostMouseCapture += (_, _) => { _g.Cancel(); if (_dragging) { _dragging = false; DragEnded?.Invoke(); } };
        MouseWheel += (_, e) => { if (Keyboard.Modifiers == ModifierKeys.Control || (Keyboard.GetKeyStates(Key.LeftCtrl) & KeyStates.Down) != 0) ResizeRequested?.Invoke(e.Delta > 0 ? 10 : -10); };
        Resize(_height);
    }

    public void SetManifest(PetManifest m) { StopAll(); _m = m; ClearCache(); Resize(_height); Rest(); }

    public void Resize(double heightDip)
    {
        _height = heightDip;
        var k = heightDip / _m.BodyHeight;
        Width = _m.CanvasWidth * k; Height = _m.CanvasHeight * k;
        ClearCache(); ShowFrame();
    }

    public void SetMood(bool dozing, bool reduced, bool carrying)
    {
        var same = _dozing == dozing && _reduced == reduced && _carrying == carrying;
        (_dozing, _reduced, _carrying) = (dozing, reduced, carrying);
        if (!same && !_bellyUp && !Playing && (_act.Loop || Current == "idle")) Rest();
    }

    private string BaseAction => _carrying ? "carry" : _bellyUp ? "belly" : _dozing ? "sleep" : "idle";

    /// <summary>回到当前该有的静息姿态。</summary>
    public void Rest() => Play(BaseAction);

    public void Play(string name, Action? done = null)
    {
        if (!IsVisible) { done?.Invoke(); return; }
        name = _m.Resolve(name);
        _frame.Stop(); _ambient.Stop();
        Current = name; _act = _m.Actions[name]; _i = 0; _done = done;
        if (_reduced && !_act.Loop) _i = _act.Frames.Count / 2;   // 减少动态：只切到代表姿势，停一下就回去
        ShowFrame(); Schedule();
        if (name == _m.Resolve("belly") || name == _m.Resolve("bellyRub")) { _belly.Stop(); _belly.Start(); }
    }

    private void Schedule()
    {
        if (_reduced)
        {
            if (_act.Loop) return;
            _frame.Interval = TimeSpan.FromMilliseconds(1100); _frame.Start(); return;
        }
        if (_act.Loop && _act.Frames.Count == 1) { StartAmbient(); return; }
        _frame.Interval = TimeSpan.FromMilliseconds(_act.Frames[_i].Ms); _frame.Start();
    }

    private void Advance()
    {
        _frame.Stop();
        if (_reduced || ++_i >= _act.Frames.Count)
        {
            if (!_act.Loop) { Finish(); return; }
            _i = 0; ShowFrame();
            if (_act.RestMs is { Length: 2 } r) { StartAmbient(_rng.Next(Math.Max(200, r[0]), Math.Max(201, r[1] + 1))); return; }
            _frame.Interval = TimeSpan.FromMilliseconds(_act.Frames[0].Ms); _frame.Start(); return;
        }
        ShowFrame();
        _frame.Interval = TimeSpan.FromMilliseconds(_act.Frames[_i].Ms); _frame.Start();
    }

    private void Finish()
    {
        var d = _done; _done = null;
        if (d is not null) { d(); return; }
        var next = _act.Next is { } n && n != "idle" ? n : BaseAction;
        Play(next);
    }

    private void StartAmbient(int ms = 4000) { _ambient.Interval = TimeSpan.FromMilliseconds(ms); _ambient.Start(); }

    /// <summary>静止一会儿后，要么再呼吸一轮，要么眨眼、动耳朵、摆尾尖。两次之间没有任何计时器高频运行。</summary>
    private void Ambient()
    {
        _ambient.Stop();
        if (Current == "idle" && BaseAction == "idle" && !Playing && _rng.NextDouble() < .62)
        {
            var pick = new[] { "blink", "blink", "ear", "tail" }[_rng.Next(4)];
            if (_m.Resolve(pick) == pick) { Play(pick); return; }
        }
        _i = 0; Schedule();
        if (_act.Frames.Count > 1 && !_reduced) return;
        if (_act.Loop && !_reduced) StartAmbient();
    }

    private void StopAll() { _frame.Stop(); _ambient.Stop(); _belly.Stop(); _bellyUp = false; _done = null; }

    public void RevealBelly() { _bellyUp = true; _belly.Stop(); _belly.Start(); Play("lieDown", () => Play("belly")); }
    public void EndBelly() { if (!_bellyUp) return; _bellyUp = false; _belly.Stop(); Play("rollBack", Rest); }

    private void ShowFrame()
    {
        if (_act.Frames.Count == 0) return;
        var f = Load(_act.Frames[_i].File);
        if (f is not null) _img.Source = f;
        var mouth = _act.Zones?.Mouth; var k = PixelsPerCanvas;
        _letter.Visibility = _carrying && mouth is not null ? Visibility.Visible : Visibility.Collapsed;
        if (mouth is not null) { Canvas.SetLeft(_letter, mouth.X * k - 34 * k); Canvas.SetTop(_letter, mouth.Y * k - 4 * k); _letter.LayoutTransform = new ScaleTransform(k, k); }
        FrameShown?.Invoke(Current, _i);
    }

    private BitmapSource? Load(string file)
    {
        if (_cache.TryGetValue(file, out var b)) { _lru.Remove(file); _lru.AddLast(file); return b; }
        try
        {
            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
            // 按实际显示大小解码，大图素材也不多占内存。
            bi.DecodePixelWidth = Math.Clamp((int)Math.Ceiling(Width * VisualTreeHelper.GetDpi(this).DpiScaleX), 16, _m.CanvasWidth);
            bi.UriSource = new Uri(Path.Combine(_m.Dir, file)); bi.EndInit(); bi.Freeze(); b = bi;
        }
        catch (Exception e) { Log.Error("frame", e); return null; } // 坏帧：保留上一帧
        _cache[file] = b; _lru.AddLast(file);
        while (_lru.Count > CacheLimit) { _cache.Remove(_lru.First!.Value); _lru.RemoveFirst(); }
        return b;
    }
    private void ClearCache() { _cache.Clear(); _lru.Clear(); }

    // ---- 鼠标 ----
    private Zone ZoneAt(Point p) => GestureRecognizer.Hit(_act.Zones, p.X / PixelsPerCanvas, p.Y / PixelsPerCanvas, _bellyUp, _carrying);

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
            case Gesture.PetHead or Gesture.RubBelly when IsBusyTouching: break;
            case Gesture.PetHead: Emit(Gesture.PetHead); break;
            case Gesture.RubBelly: Emit(Gesture.RubBelly); break;
        }
    }
    private bool IsBusyTouching => Current is "petHead" or "bellyRub" or "lieDown" or "rollBack";

    private void OnUp(object s, MouseButtonEventArgs e)
    {
        var g = _g.Up(Environment.TickCount64);
        ReleaseMouseCapture();
        if (g != Gesture.None) Emit(g);
    }

    private void Emit(Gesture g) { if (_bellyUp) { _belly.Stop(); _belly.Start(); } Gestured?.Invoke(g); }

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
        _s = new(b, pawX, dir);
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
            case PlayPhase.Watch: _pet.Play("watch"); break;
            case PlayPhase.Crouch: _pet.Play("crouch"); break;
            case PlayPhase.Pounce: _pet.Play("pounce", () => { if (!_ended) { _s.PounceEnded(); Sync(); } }); break;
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
