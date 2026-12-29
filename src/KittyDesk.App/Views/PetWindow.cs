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
    /// <summary>换方向前备好的第一张图。</summary>
    private sealed record Prepared(string File, BitmapSource Img);
    private readonly Image _img = new() { Stretch = Stretch.Fill, IsHitTestVisible = true };
    private readonly Canvas _letter;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render); private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly GestureRecognizer _g = new(); private readonly PetPlayer _p; private readonly FrameGate _gate = new();
    private readonly FrameCache<BitmapSource> _cache = new(FrameCache<BitmapSource>.DefaultBudget); private readonly FrameLoader<BitmapSource> _loader;
    private readonly CrossFade _fade = new(); private BitmapSource? _to; private byte[]? _from, _toPx, _mix; private int _clip = -1, _shown = -1; private bool _switching, _loading;
    /// <summary>现在的画面。走动时只交给 <see cref="WalkStage"/> 显示。</summary>
    private BitmapSource? _pic; private bool _absent;
    private readonly Dictionary<PetAction, string[]> _keys = [];
    private readonly ViewSwitcher<Prepared> _views; private Stage _stage = null!;
    private PetManifest _m; private double _height = 140; private bool _dragging, _passing, _carrying, _toBed; private Native.POINT _p0; private PxRect _r0; private Point _press;

    public event Action<Gesture>? Gestured; public event Action? Moved, DragEnded, MenuRequested, DragStarted, ScaleChanged; public event Action<double>? ResizeRequested;
    /// <summary>某一帧已经显示出来。玩球时用来对上“爪子碰到球”的那一帧。</summary>
    public event Action<string, int>? FrameShown;

    /// <summary>切到了某个方向，以及是否播了真实的转身动画。</summary>
    public event Action<string, bool>? ViewChanged;
    /// <summary>想看的方向没有素材或打不开。</summary>
    public event Action<string>? ViewMissing;
    /// <summary>自己活动结束，不论走完还是被打断。</summary>
    public event Action? Traveled;

    public PetPack Pack => _views.Pack;
    /// <summary>用户选的方向，普通包为空字符串。</summary>
    public string View => _views.Selected;
    /// <summary>正在显示的这个方向的清单。</summary>
    public PetManifest Manifest => _m;
    public double PixelsPerCanvas => _height / _m.BodyHeight;
    /// <summary>画布左上角在窗口里的位置（逻辑像素）。普通包总是 0。</summary>
    public (double X, double Y) Origin => _stage.Offset(_m);
    /// <summary>脚底在窗口里的比例位置，所有方向相同。</summary>
    public Foot Foot => _stage.Foot;
    /// <summary>窗口顶边到耳尖的距离（逻辑像素），气泡据此贴近猫头。站着比趴着高，走动时按正在显示的画面量，气泡才不会挡住脸。</summary>
    public double HeadRoom { get { var r = Origin.Y + _m.HeadTop * PixelsPerCanvas; return Traveling && _pic is { } b ? Math.Min(r, Origin.Y + Ears(b) * PixelsPerCanvas * _m.CanvasHeight / b.PixelHeight) : r; } }
    private (BitmapSource? Pic, int Top) _ears;
    private int Ears(BitmapSource b)
    {
        if (_ears.Pic == b) return _ears.Top; int w = b.PixelWidth, h = b.PixelHeight; var px = ArrayPool<byte>.Shared.Rent(w * h * 4);
        try { b.CopyPixels(px, w * 4, 0); _ears = (b, Pixels.Top(px, w, h)); return _ears.Top; } finally { ArrayPool<byte>.Shared.Return(px); }
    }
    public bool Playing { get => _p.Playing; set { _p.Playing = value; if (!value) _views.Pump(); } }
    public bool BellyUp => _p.BellyUp;
    public bool Dragging => _dragging;
    public bool CanPlayBall => _views.Can("pounce");
    public bool CanSleep => _views.Reaches("sleep");

    public PetWindow(PetPack pack, string? view)
    {
        _p = new(pack.Views[pack.Default], Now); _views = new(_p, Prepare, Adopt); _views.SetPack(pack, view); _m = _views.Manifest; _p.SetManifest(_m);
        _views.Switched += (v, t) => ViewChanged?.Invoke(v, t); _views.Missing += v => ViewMissing?.Invoke(v); _views.Traveled += () => { _toBed = false; EndWalk(); _cache.Trim(); Traveled?.Invoke(); };
        _loader = new(a => Dispatcher.BeginInvoke(a, DispatcherPriority.Render));
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; Title = "小猫"; Focusable = false; UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = 0;
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        _letter = Envelope(); _letter.Visibility = Visibility.Collapsed;
        var c = new Grid(); c.Children.Add(_img); c.Children.Add(new Canvas { Children = { _letter } }); Content = c;
        Native.MakeFloating(this, true);
        _p.FrameShown += (a, i) => _gate.Due(a, i, _p.Serial, Pace()); _gate.Presented += (a, i) => { MoveAlong(); FrameShown?.Invoke(a, i); }; _p.Changed += () => { Render(); _views.Pump(); };
        _loader.Loaded += (f, b) => { if (b is not null) _cache.Put(f, b, (long)b.PixelWidth * b.PixelHeight * 4); Render(); }; // 坏帧：保留上一帧
        _timer.Tick += (_, _) => { _timer.Stop(); if (_p.NextDue <= Now()) _p.Tick(); else Render(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { _timer.Stop(); CutWalk(); _track?.Hide(); } _p.SetActive(IsVisible); };
        DpiChanged += (_, _) => { CutWalk(); PlaceImage(); ResetFrames(); ScaleChanged?.Invoke(); };
        Closed += (_, _) => { _timer.Stop(); _loader.Dispose(); _track?.Close(); };
        Listen(this); MouseRightButtonUp += (_, e) => { e.Handled = true; _g.Cancel(); MenuRequested?.Invoke(); };
        MouseWheel += (_, e) => { if (Keyboard.Modifiers == ModifierKeys.Control || (Keyboard.GetKeyStates(Key.LeftCtrl) & KeyStates.Down) != 0) ResizeRequested?.Invoke(e.Delta > 0 ? 10 : -10); };
        Resize(_height);
    }

    private double Now() => _clock.Elapsed.TotalMilliseconds;

    public void SetPack(PetPack pack, string? view) { CutWalk(); _loading = true; _views.SetPack(pack, view); _m = _views.Manifest; _p.SetManifest(_m); _loading = false; Resize(_height); }

    public void Resize(double heightDip)
    {
        CutWalk(); _height = heightDip; _stage = new([.. Pack.Views.Values], heightDip); Width = _stage.Width; Height = _stage.Height;
        PlaceImage(); ResetFrames();
    }

    /// <summary>
    /// 普通包的图铺满窗口。多视角包的窗口比单个方向的画布大，把画布放到脚底对齐的位置。都按整像素，解码多大就显示多大，不再缩放一次。
    /// </summary>
    private void PlaceImage()
    {
        if (!Pack.Multi) { _img.Width = _img.Height = double.NaN; _img.Margin = default; _img.HorizontalAlignment = HorizontalAlignment.Stretch; _img.VerticalAlignment = VerticalAlignment.Stretch; return; }
        var d = Dpi; var (w, h) = ShownSize(_m); var f = _m.Foot; _img.HorizontalAlignment = HorizontalAlignment.Left; _img.VerticalAlignment = VerticalAlignment.Top;
        _img.Width = w / d; _img.Height = h / d; _img.Margin = new(Math.Round(Foot.X * _stage.Width * d - f.X * w) / d, Math.Round(Foot.Y * _stage.Height * d - f.Y * h) / d, 0, 0);
    }
    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    /// <summary>画布在屏幕上占多少物理像素。普通包以窗口取整后的宽度为准。</summary>
    private (int W, int H) ShownSize(PetManifest m) { var w = Pack.Multi ? (int)Math.Round(_stage.Size(m).W * Dpi) : (int)Math.Ceiling(Width * Dpi - 1e-6); return (w, (int)Math.Round((double)w * m.CanvasHeight / m.CanvasWidth)); }
    /// <summary>按显示大小解码，大图素材也不多占内存；不放大。</summary>
    private (int W, int H) DecodeSize(PetManifest m) { var (w, h) = ShownSize(m); return w > m.CanvasWidth ? (m.CanvasWidth, m.CanvasHeight) : w < 16 ? (16, Math.Max(1, 16 * m.CanvasHeight / m.CanvasWidth)) : (w, Math.Max(1, h)); }

    // ---- 方向 ----
    public bool SelectView(string view) => _views.Select(view);

    /// <summary>换方向之前先在后台解码第一张图，备好才换，中间不会空一拍，也不会把旧图摆到新位置上。走动途中通常已经提前解好，当场就换。</summary>
    private void Prepare(PetManifest m, string file, Action<Prepared?> ready)
    {
        if (_cache.Get(KeyOf(m, file)) is { } hit) { ready(new(file, hit)); return; }
        var (w, h) = DecodeSize(m); var path = Path.Combine(m.Dir, file);
        Task.Run(() => { try { return Decode(path, w, h); } catch (Exception e) { Log.Error("view-frame " + file, e); return null; } })
            .ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (t.Result is not { } b) ready(null); else if (DecodeSize(m) == (w, h)) ready(new(file, b)); else Prepare(m, file, ready); // 等待期间改了大小或缩放，按新尺寸重来
            }, DispatcherPriority.Render), TaskScheduler.Default);
    }

    /// <summary>换掉清单、画面和点击区。按着没松的鼠标作废，旧方向的点击区从这里起不再有效。</summary>
    private void Adopt(PetManifest m, Prepared first, Action start)
    {
        _g.Cancel(); _loading = true; try { _m = m; start(); } finally { _loading = false; }
        PlaceImage(); Turned(first);
    }

    /// <summary>要睡了或叼着信时不再走动。要睡了，这一面却没有睡觉的动作：起身转到有的那一面再睡，去的路上不算走动。</summary>
    public void SetMood(bool dozing, bool reduced, bool carrying)
    {
        if (carrying || dozing && !_toBed) _views.Halt(); _carrying = carrying; _p.SetMood(dozing, reduced, carrying);
        if (dozing && !carrying && _views.Seek("sleep")) _toBed = true; Render();
    }
    public void Rest() => _p.Rest();
    public void Sustain(string name) => _p.Sustain(name);
    public void Once(string name, Action done) => _p.Once(name, done);
    // 当前方向没有这个动作、别的方向有时，先转过去再做。
    public bool Interact(string name, bool touch = true) => _views.Borrow(name, m => _p.First(m, name, false), () => _p.Interact(name, touch)) || _p.Interact(name, touch);
    public void Preview(string name) { if (!_views.Borrow(name, m => _p.FirstOfPreview(m, name), () => _p.Preview(name))) _p.Preview(name); }
    public void RevealBelly() { if (!_views.Borrow("belly", _p.FirstOfReveal, _p.RevealBelly)) _p.RevealBelly(); }
    /// <summary>切到有扑球动作的方向再开始。开场是盯球。</summary>
    public void FaceBall(Action start) { if (!_m.Has("pounce")) _p.Rest(); if (!_views.Borrow("pounce", m => _p.First(m, "watch", true), start) && _m.Has("pounce")) start(); }
    public void EndBelly() => _p.EndBelly();

    // ---- 自己走动 ----
    public bool Traveling => _views.Traveling;
    public bool Travel(IReadOnlyList<RoamStep> steps)
    {
        if (!steps.Any(s => Roam.Moves(s.Clip))) return _views.Travel(steps); // 原地转身就在自己的窗口里播，不用换
        GetReady(); return _views.Travel(steps, go => { Cover(steps, () => { Absent(true); go(); }); Render(); });
    }
    /// <summary>整趟会经过的范围，从起身到趴下都在这块画面里，中途不换窗口。先换到这块画面再起身，交接时她还趴着。</summary>
    private void Cover(IReadOnlyList<RoamStep> steps, Action shown)
    {
        double at = 0, min = 0, max = 0; foreach (var s in steps) if (Roam.Moves(s.Clip)) { var m = Pack.Views[s.View]; at += (m.Facing == "right" ? 1 : -1) * m.Actions[s.Clip].Travel * s.Loops * _height / m.BodyHeight * Dpi; min = Math.Min(min, at); max = Math.Max(max, at); }
        _track!.Begin(Native.Rect(this), (int)Math.Floor(min), (int)Math.Ceiling(max), Dpi, shown);
    }
    /// <summary>建走路用的窗口要几十毫秒，趁她趴着没事时先建好。</summary>
    public void GetReady()
    {
        if (_track is not null) return; _track = new(this, _img); var w = _track.Window; Listen(w); if (_ignoring) Native.PassThrough(w, true);
        w.MouseRightButtonUp += (_, e) => { e.Handled = true; _views.Halt(); MenuRequested?.Invoke(); };
    }
    /// <summary>菜单开着时鼠标穿过猫。走动的画面不停重绘，有的系统每次都会把它排到菜单前面，不穿过去就点不中菜单项。</summary>
    public void IgnoreMouse(bool on) { _ignoring = on; Native.PassThrough(this, on); if (_track is not null) Native.PassThrough(_track.Window, on); }
    public void AbortTravel() => _views.Abort();
    public void HaltTravel() => _views.Halt();
    /// <summary>
    /// 走动时自己的窗口空着，只跟着挪，也不再更新画面，这样每一帧只重绘一个窗口。空的地方点得穿，鼠标都落在走路的画面上。
    /// </summary>
    private void Absent(bool on) { if (_absent == on) return; _absent = on; if (!on && _pic is not null) _img.Source = _pic; _img.Opacity = on ? 0 : 1; }
    private WalkStage? _track; private bool _ignoring; private readonly ReleaseWatch _release = new(); private readonly Footing _foot = new();

    /// <summary>播放器每换一帧，按这一帧的位移累计这一趟走了多远（物理像素，不取整），和这一帧一起排队。画面可能晚到，位置也跟着晚到。</summary>
    private double Pace() { if (_p.Touring) return _foot.Step((_m.Facing == "right" ? 1 : -1) * _p.Forward * PixelsPerCanvas * Dpi, Native.Rect(this).X); _foot.Stand(); return double.NaN; }

    /// <summary>
    /// 这一帧上屏时，把她放到这一帧的位置，到这里才取整。换图和位移放在同一次合成里，踩在地上的脚才不会抖，
    /// 所以走动时画在 <see cref="WalkStage"/> 上，自己的窗口隐去、跟着挪。
    /// </summary>
    private void MoveAlong()
    {
        if (double.IsNaN(_gate.Mark)) return; var r = Native.Rect(this); var x = _foot.Shown(_gate.Mark, r.X, _dragging); _track?.At(x); if (r.X != x) Native.Move(this, x, r.Y); Moved?.Invoke();
    }
    /// <summary>把她放到别处，走路的画面一起挪。还没走完的话，从新位置接着走，不回原来的路线。</summary>
    public void MoveTo(int x, int y)
    {
        var r = Native.Rect(this); _track?.Follow(x, y); Native.Move(this, x, y);
        if (_foot.Walking && ScreenMath.MonitorOf(r with { X = x, Y = y }, Native.Monitors()) is { Work: var w }) _foot.MoveTo(x, w.X, w.Right - r.W);
    }
    /// <summary>提着的时候不换窗口，松手再说：两个窗口一起动，位置总有先后，会看到两只。now 表示立刻。</summary>
    private void EndWalk(bool now = false) { if (_dragging && !now) return; _track?.End(now); Absent(false); }
    private void CutWalk() { _views.Abort(); EndWalk(true); }

    // ---- 画面 ----
    /// <summary>显示尺寸或素材变了：旧帧作废，按新尺寸在后台重新解码，期间保留原画面。</summary>
    private void ResetFrames()
    {
        _cache.Clear(); _keys.Clear(); _fade.Cancel(); _from = null; _switching = false; _clip = -1;
        var size = Pack.Views.Values.DistinctBy(m => m.Dir).ToDictionary(m => m.Dir, DecodeSize);
        _loader.Reset(k => { var at = k.IndexOf('|'); var (dir, f) = (k[..at], k[(at + 1)..]); var (w, h) = size[dir]; try { return Decode(Path.Combine(dir, f), w, h); } catch (Exception e) { Log.Error("frame " + f, e); return null; } });
        Render();
    }

    /// <summary>换了方向：直接换上备好的图，不做淡化。两个方向叠在一起淡化像重影，也容易被当成转身。已经解好的图留着，回头还用得上。</summary>
    private void Turned(Prepared first)
    {
        _fade.Cancel(); _from = null; _switching = false; _clip = -1; var b = first.Img;
        // 转身途中改过大小时，备好的图尺寸不对，只先顶着，不留在缓存里。
        if ((b.PixelWidth, b.PixelHeight) == DecodeSize(_m)) _cache.Put(KeyOf(_m, first.File), b, (long)b.PixelWidth * b.PixelHeight * 4); _to = b; _toPx = null; Show(b); Render();
    }

    /// <summary>缓存里每张图的名字。各方向的文件会重名，所以带上目录。“|”不能用在文件名里，不会混淆。</summary>
    private static string KeyOf(PetManifest m, string file) => m.Dir + "|" + file;
    private string[] Keys(PetManifest m, PetAction a) => _keys.TryGetValue(a, out var k) ? k : _keys[a] = [.. a.Frames.Select(f => KeyOf(m, f.File))];
    private void Show(BitmapSource b) { if (_pic == b) return; _pic = b; if (!_absent) _img.Source = b; _track?.Show(b); }

    /// <summary>在后台线程运行。先取原尺寸的预乘 alpha 像素，再自己缩小，RGBA 和调色板图的结果一致。</summary>
    private static BitmapSource Decode(string path, int w, int h)
    {
        using var s = File.OpenRead(path); var f = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        var c = new FormatConvertedBitmap(f, PixelFormats.Pbgra32, null, 0); int sw = c.PixelWidth, sh = c.PixelHeight, n = sw * sh * 4; if (w > sw || h > sh) (w, h) = (sw, sh);
        byte[] px = ArrayPool<byte>.Shared.Rent(n), small = ArrayPool<byte>.Shared.Rent(w * h * 4);
        try { c.CopyPixels(px, sw * 4, 0); Pixels.Downscale(px, sw, sh, small, w, h); var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, small, w * 4); b.Freeze(); return b; }
        finally { ArrayPool<byte>.Shared.Return(px); ArrayPool<byte>.Shared.Return(small); }
    }

    /// <summary>导入检查用：以显示图片的同一套解码器完整打开一次。</summary>
    public static (int W, int H) ProbeSize(string path)
    {
        using var s = File.OpenRead(path); var f = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        var row = new byte[(f.PixelWidth * f.Format.BitsPerPixel + 7) / 8]; f.CopyPixels(new(0, f.PixelHeight - 1, f.PixelWidth, 1), row, row.Length, 0); return (f.PixelWidth, f.PixelHeight);
    }

    private void Render()
    {
        if (_loading || !IsVisible) return; var act = _p.Action; var next = _p.Touring && _clip != _p.Serial;
        if (_clip != _p.Serial) { _clip = _p.Serial; _cache.Clip = Keys(_m, act); _switching = true; _shown = -1; }
        _cache.Position = _p.Index; if (_p.Index < _shown) _shown = -1; var file = _cache.Clip[_p.Index]; // 序号变小说明循环又从头开始
        if (_cache.Latest(_shown) is { Img: var b } now)
        {
            if (b != _to) { if (_switching && !_p.Joined && Snapshot(b)) _fade.Begin(Now(), _p.Reduced); _to = b; _toPx = null; }
            _switching = false; _shown = now.Index;
        }
        Compose(); PlaceLetter();
        // 整段动作在后台备好；接下来可能用到的动作，有空位也一并准备。走动时先备这一趟后面的三段，转身之后的方向也在内；走完的一段马上丢掉。
        if (_to is { } t) _loader.Request(_cache.Missing((long)t.PixelWidth * t.PixelHeight * 4, _views.Ahead.Take(3).Concat(_p.Upcoming.Select(a => (_m, a))).SelectMany(x => Keys(x.Item1, x.Item2)), _p.LastRound), _cache.Urgent); else _loader.Request([file]);
        if (next) _cache.Trim();
        Arm(); if (_loader.IsBad(file)) _shown = _p.Index; if (_shown >= 0) _gate.OnScreen(_shown);
    }

    /// <summary>记下此刻屏幕上的画面作为淡化起点，淡化途中再次切换也不会跳。</summary>
    private bool Snapshot(BitmapSource next)
    {
        if (_p.Reduced || _pic is not { } s || s.PixelWidth != next.PixelWidth || s.PixelHeight != next.PixelHeight) { _fade.Cancel(); _from = null; return false; }
        var n = s.PixelWidth * s.PixelHeight * 4; if (_from?.Length != n) _from = new byte[n];
        s.CopyPixels(_from, s.PixelWidth * 4, 0); return true;
    }

    private void Compose()
    {
        if (_to is null) return; var t = _fade.Progress(Now());
        if (_from is null || t >= 1) { _from = _toPx = _mix = null; Show(_to); return; }
        int w = _to.PixelWidth, h = _to.PixelHeight, n = w * h * 4;
        if (_toPx is null) { _toPx = new byte[n]; _to.CopyPixels(_toPx, w * 4, 0); }
        if (_mix?.Length != n) _mix = new byte[n]; CrossFade.Lerp(_from, _toPx, _mix, t);
        // 每一步都是一张现成的图。可写位图第一次上屏时内容可能还没送到合成线程，会空一帧。
        var step = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, _mix, w * 4); step.Freeze(); Show(step);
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
        if (show == Visibility.Visible) { var (x0, y0) = Origin; Canvas.SetLeft(_letter, x0 + mouth!.X * k - 34 * k); Canvas.SetTop(_letter, y0 + mouth.Y * k - 4 * k); if (_letter.LayoutTransform is not ScaleTransform { } x || x.ScaleX != k) _letter.LayoutTransform = new ScaleTransform(k, k); }
    }

    // ---- 鼠标 ----
    private Zone ZoneAt(Point p) { var (x, y) = Origin; return GestureRecognizer.Hit(_p.Zones, (p.X - x) / PixelsPerCanvas, (p.Y - y) / PixelsPerCanvas, BellyUp, _carrying); }

    /// <summary>她画在哪个窗口上，就在哪个窗口上接鼠标。</summary>
    private void Listen(Window w)
    {
        w.MouseMove += OnMove; w.MouseLeftButtonDown += OnDown; w.MouseLeftButtonUp += OnUp;
        w.LostMouseCapture += (_, _) => { _g.Cancel(); _passing = false; if (!_dragging) return; _dragging = false; if (PresentationSource.FromVisual(this) is null) return; DragEnded?.Invoke(); if (!Traveling) EndWalk(); }; // 提着时退出，窗口已经关了，不用再放下
    }
    /// <summary>鼠标在猫自己的窗口里的位置。</summary>
    private Point At(Window w, MouseEventArgs e) { var p = e.GetPosition(w); if (w == this) return p; PxRect a = Native.Rect(w), b = Native.Rect(this); return new(p.X + (a.X - b.X) / Dpi, p.Y + (a.Y - b.Y) / Dpi); }

    private void OnDown(object s, MouseButtonEventArgs e)
    {
        var w = (Window)s; _views.Halt(); _passing = Traveling; // 走着的时候被点到，先停下。这一下只算叫停，拖得够远才算提起来
        _press = At(w, e); Native.GetCursorPos(out _p0); w.CaptureMouse(); _release.Down(Native.ButtonHeld); _g.Down(_passing ? Zone.Body : ZoneAt(_press), _press.X, _press.Y);
    }

    private void OnMove(object s, MouseEventArgs e)
    {
        // 松手的消息丢了，不能一直粘在鼠标上
        var w = (Window)s; if (w.IsMouseCaptured && _release.Lost(e.LeftButton == MouseButtonState.Pressed, Native.ButtonHeld, e.Timestamp, Environment.TickCount)) { w.ReleaseMouseCapture(); return; }
        Native.GetCursorPos(out var c); void Follow() { MoveTo(_r0.X + c.X - _p0.X, _r0.Y + c.Y - _p0.Y); Moved?.Invoke(); }
        if (_dragging) { Follow(); return; } if (Traveling && !_passing) return;
        // 她还在走，鼠标没动，相对她的位置也会变，所以只看鼠标自己移了多远
        var p = _passing ? new(_press.X + (c.X - _p0.X) / Dpi, _press.Y + (c.Y - _p0.Y) / Dpi) : At(w, e);
        switch (_g.Move(ZoneAt(p), p.X, p.Y, Environment.TickCount64))
        {
            case Gesture.Drag: _r0 = Native.Rect(this); _dragging = true; DragStarted?.Invoke(); Follow(); break; // 按下以后她可能又走了几步，从现在的位置提起来
            case Gesture.PetHead: Gestured?.Invoke(Gesture.PetHead); break;
            case Gesture.RubBelly: Gestured?.Invoke(Gesture.RubBelly); break;
        }
    }

    private void OnUp(object s, MouseButtonEventArgs e)
    {
        var g = _g.Up(Environment.TickCount64); if (_passing) g = Gesture.None;
        ((Window)s).ReleaseMouseCapture();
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

/// <summary>
/// 走动时的画面：一块盖住整段路的透明窗口，猫在里面横移。平时是空的，缩成一小块。
/// 整趟只在两头与猫自己的窗口交接一次，都在她趴着的时候。新出现的那个先画好，排到前面，另一个才从底下退场，所以中间不会空，也看不到第一次绘制和清空时的闪动。
/// </summary>
internal sealed class WalkStage
{
    /// <summary>
    /// 都按合成次数算。Empty：挪好位置、改好大小之后，等多久再放上画面。Overlap：两个窗口重叠多久，约 0.4 秒，机器忙、画面大时要这么久才画好。Front：新的排到前面之后，等多久再撤旧的。
    /// </summary>
    private const int Empty = 6, Overlap = 24, Front = 3;
    private readonly Window _pet, _w; private readonly Image _src, _img = new() { Stretch = Stretch.Fill, Visibility = Visibility.Hidden };
    private int _x, _y, _px, _py, _n; private double _dpi = 1; private (int At, Action Do)[] _plan = [];
    /// <summary>她正画在这里。</summary>
    public bool Active { get; private set; }
    /// <summary>还看得见，包括交接时的重叠。</summary>
    private bool InUse => Active || _img.Visibility == Visibility.Visible;
    public Window Window => _w;

    public WalkStage(Window pet, Image src)
    {
        (_pet, _src) = (pet, src); RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        _w = new() { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, UseLayoutRounding = true, Title = "小猫走路", WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = 16, Height = 16, Content = new Canvas { Children = { _img } } };
        Native.MakeFloating(_w, true); var r = Native.Rect(pet); (_x, _y) = (r.X, r.Y); Native.Move(_w, _x, _y); if (pet.IsVisible) _w.Show();
    }

    /// <param name="pet">猫的窗口现在的位置。</param>
    /// <param name="min">最左会比现在偏多少物理像素，零或负数。</param>
    /// <param name="max">最右会偏多少。</param>
    /// <param name="shown">这块画面已经上屏，可以隐去原来的窗口了。</param>
    public void Begin(PxRect pet, int min, int max, double dpi, Action shown)
    {
        _img.Visibility = Visibility.Hidden; Active = true; _dpi = dpi; (_x, _y) = (pet.X + min, _py = pet.Y); _w.Width = (pet.W + max - min) / dpi; _w.Height = pet.H / dpi; if (!_w.IsVisible) _w.Show();
        Native.Move(_w, _x, _y); Native.Behind(_w, _pet); _img.Source = _src.Source; At(pet.X); Run((Empty, () => _img.Visibility = Visibility.Visible), (Empty + Overlap, () => Native.Above(_w, _pet)), (Empty + Overlap + Front, shown));
    }
    public void At(int petX) { if (!Active) return; _px = petX; (_img.Width, _img.Height) = (_src.Width, _src.Height); Canvas.SetTop(_img, _src.Margin.Top); Canvas.SetLeft(_img, (petX - _x) / _dpi + _src.Margin.Left); }
    public void Show(BitmapSource b) { if (InUse) _img.Source = b; }
    /// <summary>她被放到了别处，连同路线一起挪。两头交接时两个窗口都看得见，也要一起动。按她应该在的位置算，不看窗口实际在哪：系统可能不让窗口越过屏幕边缘，照实际位置累加会越差越远。</summary>
    public void Follow(int petX, int petY) { if (InUse) Native.Move(_w, _x += petX - _px, _y += petY - _py); (_px, _py) = (petX, petY); }
    /// <summary>
    /// 猫自己的窗口在底下画好，排到前面盖住了，才清空这块画面。看得见的画面一下子撤掉时，腾出来的地方可能先黑一下，直接撤就是一只全黑的猫。
    /// 窗口也不隐藏、不挪到屏幕外：那样再出现时要从头绘制，有时还会先出现在别的高度。now 表示立刻看不见。
    /// </summary>
    public void End(bool now)
    {
        if (!Active && !now) return; Active = false; void Clear() { _img.Visibility = Visibility.Hidden; _img.Source = null; _w.Width = _w.Height = 16; }
        if (now) { Run(); Clear(); } else Run((Overlap, () => Native.Above(_pet, _w)), (Overlap + Front, Clear));
    }
    public void Hide() => _w.Hide();
    public void Close() { Run(); _w.Close(); }

    /// <summary>在之后的第几次合成时做什么。后来的安排顶掉前面的。</summary>
    private void Run(params (int, Action)[] plan) { CompositionTarget.Rendering -= Count; (_plan, _n) = (plan, 0); if (plan.Length > 0) CompositionTarget.Rendering += Count; }
    private void Count(object? s, EventArgs e)
    {
        var plan = _plan; _n++; foreach (var (at, act) in plan) if (at == _n) act(); if (_plan == plan && _n >= plan[^1].At) CompositionTarget.Rendering -= Count;
        if (Active && Native.Rect(_w) is var r && (r.X, r.Y) != (_x, _y)) Native.Move(_w, _x, _y); // 第一次显示或改大小后可能被系统挪动，核对几次
    }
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
        var (x0, y0) = pet.Origin; double pawX = paw is null ? pet.Width / 2 : x0 + (dir < 0 ? paw.X - 30 : paw.X + paw.W + 30) * k, floor = pet.Manifest.Anchor.Y > 0 ? y0 + pet.Manifest.Anchor.Y * k : pet.Height;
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
