using System.Text.Json.Serialization;

namespace KittyDesk.Core;

/// <summary>pet.json：美术资源与动作的全部约定。坐标单位都是画布像素。</summary>
public sealed class PetManifest
{
    public string Name { get; set; } = "";
    /// <summary>原型素材会在界面上明确标注。</summary>
    public bool Prototype { get; set; }
    public string? Credits { get; set; }
    public int CanvasWidth { get; set; }
    public int CanvasHeight { get; set; }
    /// <summary>猫在画布里实际有多高（待机时脚底到耳尖）。用来把“猫高 140”换算成画布大小；不填按整张画布算。</summary>
    public int BodyHeight { get; set; }
    /// <summary>猫面朝哪一侧（以画面为准）。球只会抛向这一侧，程序不会镜像图片。</summary>
    public string Facing { get; set; } = "left";
    public Pt Anchor { get; set; } = new();
    public Dictionary<string, PetAction> Actions { get; set; } = [];
    [JsonIgnore] public string Dir { get; set; } = "";

    public static readonly string[] KnownActions =
        ["idle", "blink", "ear", "tail", "lookUp", "petHead", "stretch", "paw", "sleep", "lieDown", "belly", "bellyRub", "rollBack", "watch", "crouch", "pounce", "carry"];

    /// <summary>待机时耳尖在画布里的高度。有脚底锚点就直接推算，没有才估计。</summary>
    public double HeadTop => Anchor.Y > 0 ? Math.Clamp(Anchor.Y - BodyHeight, 0, CanvasHeight) : (CanvasHeight - BodyHeight) * .65;

    /// <summary>缺动作时的替代，最后都落到 idle。</summary>
    public string Resolve(string action)
    {
        if (Has(action)) return action;
        var alt = action switch { "petHead" => "blink", "carry" => "lookUp", "watch" => "lookUp", "crouch" => "watch", "bellyRub" => "belly", _ => "idle" };
        return Has(alt) ? alt : "idle";
    }

    private bool Has(string a) => Actions.TryGetValue(a, out var x) && x.Frames.Count > 0;

    public static PetManifest Load(string dir)
    {
        var m = System.Text.Json.JsonSerializer.Deserialize<PetManifest>(File.ReadAllText(Path.Combine(dir, "pet.json")), Json.Options)
                ?? throw new FormatException("pet.json 是空的。");
        m.Dir = Path.GetFullPath(dir);
        // 手写的清单可能留空，统一成空集合，后面不用处处判断。
        m.Actions = (m.Actions ?? []).Where(x => x.Value is not null).ToDictionary(); m.Name ??= ""; m.Facing ??= ""; m.Anchor ??= new();
        foreach (var a in m.Actions.Values) { a.Frames ??= []; a.Drop(f => f is null || string.IsNullOrWhiteSpace(f.File)); }
        return m;
    }

    /// <summary>返回必须修正的错误和仅供参考的提醒，同时把缺失的帧剔除。</summary>
    public (List<string> Errors, List<string> Warnings) Validate()
    {
        var err = new List<string>(); var warn = new List<string>();
        if (CanvasWidth is < 32 or > 4096 || CanvasHeight is < 32 or > 4096) err.Add("canvasWidth / canvasHeight 应在 32 到 4096 之间。");
        if (BodyHeight <= 0 || BodyHeight > CanvasHeight) BodyHeight = CanvasHeight;
        if (Facing is not ("left" or "right")) err.Add("facing 只能是 left 或 right。");
        foreach (var (id, a) in Actions)
        {
            if (!KnownActions.Contains(id)) warn.Add($"{id}：不认识的动作名，不会被用到。");
            if (a.Frames.Count == 0 && a.Pattern is { } pat && a.Count > 0)
                for (var i = 0; i < Math.Min(a.Count, 600); i++) a.Frames.Add(new() { File = pat.Replace("{n}", i.ToString("000")), Ms = a.FrameMs });
            a.Drop(f =>
            {
                string full; try { full = Path.GetFullPath(Path.Combine(Dir, f.File)); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { err.Add($"{id}：有一帧的文件名无效。"); return true; }
                // 清单里的路径不能跑出素材目录。
                if (!full.StartsWith(Dir + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { err.Add($"{id}：{f.File} 指向素材目录之外。"); return true; }
                if (File.Exists(full)) return false;
                warn.Add($"{id}：缺少 {f.File}，已跳过。"); return true;
            });
            foreach (var f in a.Frames) f.Ms = Math.Clamp(f.Ms, 16, 60000);
            if (a.Next is { } n && !Actions.ContainsKey(n)) warn.Add($"{id}：结束动作 {n} 不存在，改为 idle。");
        }
        if (!Has("idle")) err.Add("至少要有 idle（趴着等她）这个动作。");
        else if (Actions["idle"].Zones?.Head is not { W: > 0, H: > 0 }) warn.Add("idle：没有头部点击区（zones.head），点头不会有反应。");
        foreach (var k in KnownActions) if (!Has(k)) warn.Add(Resolve(k) == "idle" ? $"{k}：还没有素材，暂时不会出现。" : $"{k}：还没有素材，会用“{Resolve(k)}”代替。");
        return (err, warn);
    }
}

public sealed class PetAction
{
    public List<PetFrame> Frames { get; set; } = [];
    /// <summary>省事写法：pattern 如 "idle/{n}.png"，配合 count 与 frameMs。</summary>
    public string? Pattern { get; set; }
    public int Count { get; set; }
    public int FrameMs { get; set; } = 100;
    public bool Loop { get; set; }
    /// <summary>循环动作每轮之间静止多久（毫秒，最小与最大）。静止时完全不渲染。</summary>
    public int[]? RestMs { get; set; }
    public string? Next { get; set; }
    /// <summary>pounce：爪子碰到球的帧序号，从 0 开始。</summary>
    public int ContactFrame { get; set; }
    public Zones? Zones { get; set; }

    /// <summary>去掉不能用的帧。触球序号跟着前移，仍指向原来那张图；那张图本身没了就用它后面的一张。</summary>
    public void Drop(Predicate<PetFrame> bad)
    {
        int i = 0, before = 0; var contact = ContactFrame;
        Frames.RemoveAll(f => { var b = bad(f); if (b && i < contact) before++; i++; return b; });
        ContactFrame = Math.Clamp(contact - before, 0, Math.Max(0, Frames.Count - 1));
    }
}

public sealed class PetFrame { public string File { get; set; } = ""; public int Ms { get; set; } = 100; }
public sealed class Pt { public double X { get; set; } public double Y { get; set; } }

public sealed class Box
{
    public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; }
    /// <summary>按内切椭圆判断，比矩形更贴身。</summary>
    public bool Contains(double px, double py)
    {
        if (W <= 0 || H <= 0) return false;
        double a = (px - X - W / 2) / (W / 2), b = (py - Y - H / 2) / (H / 2);
        return a * a + b * b <= 1;
    }
}

public sealed class Zones
{
    public Box? Head { get; set; }
    public Box? Belly { get; set; }
    public Box? Rear { get; set; }
    public Box? Paw { get; set; }
    public Pt? Mouth { get; set; }
}

public enum Zone { Body, Head, Belly, Rear, Paw, Mouth }
public enum Gesture { None, PetHead, RubBelly, RevealBelly, Drag, PawTap, TriplePaw, Tap, OpenNote }

/// <summary>把鼠标动作翻译成对猫的意图。不依赖任何界面类型，便于测试。时间单位毫秒，坐标单位逻辑像素。</summary>
public sealed class GestureRecognizer
{
    public const double DragThreshold = 6;
    private const double DoubleMs = 450, TripleMs = 1600, StrokeMs = 1400, StrokeTravel = 70;
    private bool _down, _moved;
    private Zone _downZone;
    private double _dx, _dy;
    private readonly List<double> _paws = [];
    private double _lastRear = -1e9;
    private Zone? _strokeZone; private double _strokeStart, _strokeDist, _lx, _ly; private int _turns, _dirX, _dirY;

    public static Zone Hit(Zones? z, double x, double y, bool bellyUp, bool carrying)
    {
        if (z is null) return Zone.Body;
        if (carrying && z.Mouth is { } m && Math.Abs(x - m.X) < 60 && Math.Abs(y - m.Y) < 45) return Zone.Mouth;
        if (bellyUp && z.Belly?.Contains(x, y) == true) return Zone.Belly;
        if (z.Paw?.Contains(x, y) == true) return Zone.Paw;
        if (z.Head?.Contains(x, y) == true) return Zone.Head;
        if (!bellyUp && z.Rear?.Contains(x, y) == true) return Zone.Rear;
        return Zone.Body;
    }

    public void Down(Zone z, double x, double y) { (_down, _moved, _downZone, _dx, _dy) = (true, false, z, x, y); ResetStroke(); }

    public Gesture Move(Zone z, double x, double y, double t)
    {
        if (_down && _downZone is not (Zone.Head or Zone.Belly))
        {
            if (_moved || Math.Sqrt((x - _dx) * (x - _dx) + (y - _dy) * (y - _dy)) < DragThreshold) return Gesture.None;
            _moved = true; _paws.Clear(); _lastRear = -1e9;
            return Gesture.Drag;
        }
        return Stroke(z, x, y, t);
    }

    /// <summary>来回抚摸才算，鼠标只是路过不会打扰猫。</summary>
    private Gesture Stroke(Zone z, double x, double y, double t)
    {
        if (z is not (Zone.Head or Zone.Belly)) { ResetStroke(); return Gesture.None; }
        if (_strokeZone != z || t - _strokeStart > StrokeMs) { ResetStroke(); (_strokeZone, _strokeStart, _lx, _ly) = (z, t, x, y); return Gesture.None; }
        double dx = x - _lx, dy = y - _ly;
        if (Math.Abs(dx) >= 2) { var d = Math.Sign(dx); if (_dirX != 0 && d != _dirX) _turns++; _dirX = d; }
        if (Math.Abs(dy) >= 2) { var d = Math.Sign(dy); if (_dirY != 0 && d != _dirY) _turns++; _dirY = d; }
        _strokeDist += Math.Sqrt(dx * dx + dy * dy); (_lx, _ly) = (x, y);
        if (_strokeDist < StrokeTravel || _turns < 1) return Gesture.None;
        ResetStroke(); _moved = true;
        return z == Zone.Head ? Gesture.PetHead : Gesture.RubBelly;
    }

    public Gesture Up(double t)
    {
        if (!_down) return Gesture.None;
        _down = false;
        if (_moved) return Gesture.None;
        switch (_downZone)
        {
            case Zone.Mouth: return Gesture.OpenNote;
            case Zone.Head: return Gesture.PetHead;
            case Zone.Belly: return Gesture.RubBelly;
            case Zone.Paw:
                _paws.RemoveAll(p => t - p > TripleMs); _paws.Add(t);
                if (_paws.Count < 3) return Gesture.PawTap;
                _paws.Clear(); return Gesture.TriplePaw;
            case Zone.Rear or Zone.Body:
                if (t - _lastRear <= DoubleMs) { _lastRear = -1e9; return Gesture.RevealBelly; }
                _lastRear = t; return Gesture.Tap;
            default: return Gesture.None;
        }
    }

    public void Cancel() { _down = false; _moved = false; ResetStroke(); }
    private void ResetStroke() => (_strokeZone, _strokeDist, _turns, _dirX, _dirY) = (null, 0, 0, 0, 0);
}

/// <summary>一颗小球：重力、回弹、滚动摩擦、四壁。单位逻辑像素与秒。</summary>
public sealed class Ball
{
    public const double Gravity = 1500, Restitution = 0.62, WallRestitution = 0.55, Rolling = 1.6, Radius = 11;
    public double X, Y, Vx, Vy, Angle;
    public double Left, Right, Top, Floor;
    public bool Resting => Math.Abs(Vx) < 6 && Math.Abs(Vy) < 1 && Y >= Floor - Radius - 0.5;
    public bool Slow => Y > Floor - Radius - 26 && Math.Abs(Vy) < 170 && Math.Abs(Vx) < 230;

    public void Step(double dt)
    {
        // 帧间隔被仿真拖长时拆成小步，防止球穿出边界。
        for (dt = Math.Min(dt, 0.1); dt > 0; dt -= 0.008) Sub(Math.Min(dt, 0.008));
    }

    private void Sub(double h)
    {
        Vy += Gravity * h; X += Vx * h; Y += Vy * h; Angle += Vx * h / Radius * 180 / Math.PI;
        if (Y > Floor - Radius)
        {
            Y = Floor - Radius;
            Vy = Vy > 70 ? -Vy * Restitution : 0;
            if (Vy == 0) { Vx *= Math.Exp(-Rolling * h); if (Math.Abs(Vx) < 5) Vx = 0; } else Vx *= 0.97;
        }
        if (Y < Top + Radius) { Y = Top + Radius; Vy = Math.Abs(Vy) * WallRestitution; }
        if (X < Left + Radius) { X = Left + Radius; Vx = Math.Abs(Vx) * WallRestitution; }
        if (X > Right - Radius) { X = Right - Radius; Vx = -Math.Abs(Vx) * WallRestitution; }
    }
}

public enum PlayPhase { Watch, Crouch, Pounce, Recover, Done }

/// <summary>玩球的流程：先注视，球慢下来再伏低，扑出；只有爪子碰到球的那一帧才改变球速。</summary>
public sealed class PlaySession(Ball ball, double pawX, int dir, Random? rng = null, double pounceSeconds = 1)
{
    public const double Reach = 46, MaxSeconds = 25; public const int MaxBats = 4;
    private readonly Random _rng = rng ?? Random.Shared;
    private double _t, _phaseT;
    public Ball Ball { get; } = ball;
    public PlayPhase Phase { get; private set; } = PlayPhase.Watch;
    public int Bats { get; private set; }

    public void Throw() { Ball.Vx = dir * (240 + _rng.NextDouble() * 90); Ball.Vy = -(330 + _rng.NextDouble() * 120); Set(PlayPhase.Watch); }
    private void Set(PlayPhase p) { Phase = p; _phaseT = 0; }

    public void Update(double dt)
    {
        if (Phase == PlayPhase.Done) return;
        _t += dt; _phaseT += dt; Ball.Step(dt);
        if (Phase is PlayPhase.Watch or PlayPhase.Crouch)
        {
            // 球停在远处时轻轻滚回爪边，猫不用在桌面上乱跑。
            if (Ball.Resting && !InReach) { Ball.Vx = -dir * 150; Ball.Vy = -120; }
        }
        if (Phase == PlayPhase.Watch && _phaseT > 0.7 && Ball.Slow && Math.Abs(Ball.X - pawX) < Reach * 3) Set(PlayPhase.Crouch);
        else if (Phase == PlayPhase.Crouch && _phaseT > 0.45 && InReach && Ball.Slow) Set(PlayPhase.Pounce);
        // 扑球本该由动画结束来收尾。回调没来时自己结束，不能一直等下去。
        else if (Phase == PlayPhase.Pounce && _phaseT > pounceSeconds + 1) PounceEnded();
        if (_t > MaxSeconds && Phase != PlayPhase.Pounce) Set(PlayPhase.Done);
    }

    public bool InReach => Math.Abs(Ball.X - pawX) < Reach;

    /// <summary>由动画在接触帧调用。</summary>
    public bool Contact()
    {
        if (Phase != PlayPhase.Pounce || !InReach) return false;
        Bats++;
        Ball.Vx = dir * (190 + _rng.NextDouble() * 120); Ball.Vy = -(200 + _rng.NextDouble() * 150);
        return true;
    }

    /// <summary>扑球动画播完。</summary>
    public void PounceEnded() { if (Phase == PlayPhase.Pounce) Set(Bats >= MaxBats || _t > MaxSeconds ? PlayPhase.Done : PlayPhase.Watch); }
}
