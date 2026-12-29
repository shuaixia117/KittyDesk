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
    /// <summary>
    /// 转到相邻方向的真实转身动画，键是目标方向。画在这个方向的画布上，首帧接本方向的待机，末帧接目标方向的待机。
    /// 没有就直接切换到目标方向，那不是转身。
    /// </summary>
    public Dictionary<string, PetAction> Turns { get; set; } = [];
    /// <summary>多视角索引：方向名到子文件夹。写了它，这份清单就只是索引，见 <see cref="PetPack"/>。</summary>
    public Dictionary<string, string>? Views { get; set; }
    public string? DefaultView { get; set; }
    [JsonIgnore] public string Dir { get; set; } = "";
    /// <summary>最近一次检查中跳过和停用的记录，写进日志用。只含动作名和包内的相对路径。</summary>
    [JsonIgnore] public List<string> Log { get; } = [];

    public static readonly string[] KnownActions =
        ["idle", "blink", "ear", "tail", "lookUp", "petHead", "stretch", "paw", "sleep", "lieDown", "belly", "bellyRub", "rollBack", "watch", "crouch", "pounce", "carry"];

    /// <summary>待机时耳尖在画布里的高度。有脚底锚点就直接推算，没有才估计。</summary>
    public double HeadTop => Anchor.Y > 0 ? Math.Clamp(Anchor.Y - BodyHeight, 0, CanvasHeight) : (CanvasHeight - BodyHeight) * .65;

    /// <summary>脚底锚点在画布中的比例位置。没写锚点就取画布底边中点。</summary>
    [JsonIgnore] public Foot Foot => new(Anchor.X > 0 && Anchor.X < CanvasWidth ? Anchor.X / CanvasWidth : .5, Anchor.Y > 0 ? Math.Min(1, Anchor.Y / CanvasHeight) : 1);

    /// <summary>缺动作时的替代，最后都落到 idle。</summary>
    public string Resolve(string action)
    {
        if (Has(action)) return action;
        var alt = action switch { "petHead" => "blink", "carry" => "lookUp", "watch" => "lookUp", "crouch" => "watch", "bellyRub" => "belly", _ => "idle" };
        return Has(alt) ? alt : "idle";
    }

    public bool Has(string a) => Actions.TryGetValue(a, out var x) && x.Frames.Count > 0;

    public static PetManifest Load(string dir)
    {
        var m = System.Text.Json.JsonSerializer.Deserialize<PetManifest>(File.ReadAllText(Path.Combine(dir, "pet.json")), Json.Options)
                ?? throw new FormatException("pet.json 是空的。");
        m.Dir = Path.GetFullPath(dir);
        // 手写的清单可能留空，统一成空集合，后面不用处处判断。
        m.Actions = (m.Actions ?? []).Where(x => x.Value is not null).ToDictionary(); m.Turns = (m.Turns ?? []).Where(x => x.Value is not null).ToDictionary(); m.Name ??= ""; m.Facing ??= ""; m.Anchor ??= new();
        foreach (var a in m.Actions.Values.Concat(m.Turns.Values)) a.Frames ??= [];
        return m;
    }

    /// <summary>
    /// 返回必须修正的错误和供参考的提醒，同时把不能用的帧剔除。缺帧分三级：少量时跳过；缺得多或缺触球帧时停用这个动作，
    /// 由 <see cref="Resolve"/> 退回替代动作或待机；待机本身不能用时整包作废。可以重复调用，每次都从清单原样算起。
    /// </summary>
    /// <param name="partial">这是多视角包里的一个方向。缺动作和点击区属于正常，由整包一起判断。</param>
    public (List<string> Errors, List<string> Warnings) Validate(bool partial = false)
    {
        var err = new List<string>(); var other = new List<string>(); var skipped = new List<string>(); var off = new List<(string Id, PetAction A, string Files)>(); Log.Clear();
        if (CanvasWidth is < 32 or > 4096 || CanvasHeight is < 32 or > 4096) err.Add("canvasWidth / canvasHeight 应在 32 到 4096 之间。");
        if (BodyHeight <= 0 || BodyHeight > CanvasHeight) BodyHeight = CanvasHeight;
        if (Facing is not ("left" or "right")) err.Add("facing 只能是 left 或 right。");
        foreach (var (id, a) in Actions.Concat(Turns.Select(t => KeyValuePair.Create("turns." + t.Key, t.Value))))
        {
            var turn = id.StartsWith("turns."); if (id == Roam.Walk && !(a.Travel > 0 && a.Travel < CanvasWidth * 4)) other.Add("walk：没有写 stride 或逐帧的 forward（前进多少画布像素），暂时不会自己走。");
            if (id == Roam.Walk && Actions.ContainsKey(Roam.Start) != Actions.ContainsKey(Roam.Stop)) other.Add("start 和 stop 要一起提供，暂时不会自己走。");
            if (id is Roam.Start or Roam.Walk or Roam.Stop && a.Frames.Any(f => Math.Abs(f.Forward) > CanvasWidth)) { other.Add($"{id}：有一帧的 forward 超过画布宽度，按 0 处理。"); foreach (var f in a.Frames) if (Math.Abs(f.Forward) > CanvasWidth) f.Forward = 0; } if (!turn && !KnownActions.Contains(id) && !Roam.Actions.Contains(id)) other.Add($"{id}：不认识的动作名，不会被用到。");
            var (loss, gone) = a.Sift(id == "pounce", f =>
            {
                string full; try { full = Path.GetFullPath(Path.Combine(Dir, f.File)); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { err.Add($"{id}：有一帧的文件名无效。"); return false; }
                // 清单里的路径不能跑出素材目录。
                if (!full.StartsWith(Dir + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { err.Add($"{id}：{f.File} 指向素材目录之外。"); return false; }
                return File.Exists(full);
            });
            foreach (var f in a.Frames) f.Ms = Math.Clamp(f.Ms, 16, 60000);
            if (a.Next is { } n && !Actions.ContainsKey(n)) other.Add($"{id}：结束动作 {n} 不存在，改为 idle。");
            if (loss.Missing == 0 && !loss.Severe) continue;
            var files = gone.Count == 0 ? "" : string.Join("、", gone.Take(5)) + (gone.Count > 5 ? $" 等 {gone.Count} 张" : "");
            if (!loss.Severe) { var t = $"缺 {loss.Missing}/{loss.Total} 帧，已跳过：{files}"; skipped.Add($"{id}：{t}"); Log.Add($"跳过 {id}：{t}"); }
            else if (id == "idle") err.Add($"idle：{a.Disabled}。待机是所有动作的退路，不能停用，整包不能用。缺少：{files}");
            else off.Add((id, a, files));
        }
        if (!Has("idle")) { if (!Actions.TryGetValue("idle", out var i) || i.Disabled is null) err.Add("至少要有 idle（趴着等她）这个动作。"); }
        else if (!partial && Actions["idle"].Zones?.Head is not { W: > 0, H: > 0 }) other.Add("idle：没有头部点击区（zones.head），点头不会有反应。");
        var warn = new List<string>();
        foreach (var (id, a, files) in off)
        {
            var then = id.StartsWith("turns.") ? "改为直接切换方向" : partial ? "这个方向暂时不用它" : id == "pounce" ? "暂时不能玩球" : Resolve(id) is var r && r == "idle" ? "暂时没有反应" : $"暂用“{r}”代替"; var tail = files == "" ? "" : $"缺少：{files}";
            warn.Add($"{id}：{a.Disabled}，已停用，{then}。{tail}"); Log.Add($"停用 {id}：{a.Disabled}，{then}。{tail}");
        }
        warn.AddRange(skipped); warn.AddRange(other);
        if (!partial) foreach (var k in KnownActions) if (!Has(k) && !(Actions.TryGetValue(k, out var x) && x.Disabled is not null)) warn.Add(Resolve(k) == "idle" ? $"{k}：还没有素材，暂时不会出现。" : $"{k}：还没有素材，会用“{Resolve(k)}”代替。");
        return (err, warn);
    }
}

/// <summary>窗口里脚底锚点的位置，按窗口宽高的比例。与缩放、体型无关。</summary>
public readonly record struct Foot(double X, double Y);

/// <summary>一个动作缺帧的程度。分级的界线都在这里。</summary>
public sealed record FrameLoss(int Total, int Missing, int Longest, bool KeyMissing)
{
    /// <summary>连续缺到这么多帧还能跳过。按每帧约 50 毫秒算是 0.15 秒，与切换淡化相当；再长就是明显的跳变。</summary>
    public const int MaxRun = 3;
    /// <summary>合计最多缺这个比例。帧数很少的动作至少容许缺一帧。</summary>
    public const double MaxShare = .2;
    public bool Severe => KeyMissing || Total > 0 && (Missing == Total || Longest > MaxRun || Missing > Math.Max(1, (int)(Total * MaxShare)));

    /// <param name="loop">循环动作首尾相接，跨过接缝的缺口也算连续。</param>
    /// <param name="key">缺了就不能用的帧，没有则为空。</param>
    public static FrameLoss Of(IReadOnlyList<bool> ok, bool loop, int? key)
    {
        int n = ok.Count, run = 0, longest = 0;
        for (var i = 0; i < (loop ? n * 2 : n); i++) { run = ok[i % n] ? 0 : run + 1; longest = Math.Max(longest, run); }
        return new(n, ok.Count(x => !x), Math.Min(longest, n), key is { } k && n > 0 && (k < 0 || k >= n || !ok[k]));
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
    /// <summary>walk：走完一轮前进多少画布像素，匀速。按脚踩在地上的那段位移量，填错会打滑。帧上写了 forward 时以 forward 为准。</summary>
    public double Stride { get; set; }
    /// <summary>
    /// stop：从走路途中的哪一帧可以接进来。键是 walk 或 start，值按那个动作的帧序号排列，写接到本动作的第几帧，空表示这一帧接不上。
    /// 接的是同一个步态相位的下一帧，脚步才连得上。不写时只在走完一轮后从头接。
    /// </summary>
    public Dictionary<string, int?[]>? Enter { get; set; }
    /// <summary>逐帧写了位移，不是匀速。</summary>
    [JsonIgnore] public bool Paced => Frames.Any(f => f.Forward != 0);
    /// <summary>播完一轮前进多少画布像素。</summary>
    [JsonIgnore] public double Travel => Paced ? Frames.Sum(f => f.Forward) : Stride;
    /// <summary>turns：这段转身是站着转的，首尾接站姿（rise 的末帧、settle 的首帧）。不写就是趴着转。</summary>
    public bool Standing { get; set; }
    public Zones? Zones { get; set; }

    /// <summary>因缺帧被停用的原因，为空表示没有停用。</summary>
    [JsonIgnore] public string? Disabled { get; private set; }
    /// <summary>清单里写了、文件也在的帧，包括已停用动作的。导入时全部带走，原因日后仍查得到。</summary>
    [JsonIgnore] public IReadOnlyList<PetFrame> Present { get; private set; } = [];
    private List<PetFrame?>? _listed; private int _contact;

    /// <summary>核对每一帧，只留能用的。触球序号跟着前移，仍指向原来那张图。</summary>
    internal (FrameLoss Loss, List<string> Gone) Sift(bool hasContact, Func<PetFrame, bool> exists)
    {
        if (_listed is null)
        {
            if (Frames.Count == 0 && Pattern is { } p && Count > 0) for (var i = 0; i < Math.Min(Count, 600); i++) Frames.Add(new() { File = p.Replace("{n}", i.ToString("000")), Ms = FrameMs });
            _listed = [.. Frames]; _contact = ContactFrame;
        }
        var ok = _listed.Select(f => f is not null && !string.IsNullOrWhiteSpace(f.File) && exists(f)).ToList(); var loss = FrameLoss.Of(ok, Loop, hasContact ? _contact : null);
        var gone = _listed.Where((_, i) => !ok[i]).Select(f => string.IsNullOrWhiteSpace(f?.File) ? "（空条目）" : f.File).Distinct().ToList();
        Present = [.. _listed.Where((_, i) => ok[i])!]; Frames = loss.Severe ? [] : [.. Present]; Disabled = null; ContactFrame = _contact;
        if (loss.Severe) Disabled = (!loss.KeyMissing ? "" : _contact < 0 || _contact >= loss.Total ? $"触球帧 contactFrame={_contact} 不在 0 到 {loss.Total - 1} 之间，" : $"触球帧 {_listed[_contact]?.File ?? "（空条目）"} 缺失，") + $"缺 {loss.Missing}/{loss.Total} 帧、最长连续 {loss.Longest} 帧";
        else if (hasContact) ContactFrame = ok.Take(_contact).Count(x => x);
        // 跳过的帧不能带走位移，否则脚会滑：并到下一张还在的图上，末尾的并到最后一张。相位对应关系不再可靠，不用了。
        if (loss.Missing > 0) { Enter = null; if (!loss.Severe) { var kept = 0; var debt = 0.0; for (var i = 0; i < ok.Count; i++) if (!ok[i]) debt += _listed[i]?.Forward ?? 0; else { if (debt != 0) Frames[kept] = new() { File = Frames[kept].File, Ms = Frames[kept].Ms, Forward = Frames[kept].Forward + debt }; debt = 0; kept++; } if (debt != 0) Frames[^1] = new() { File = Frames[^1].File, Ms = Frames[^1].Ms, Forward = Frames[^1].Forward + debt }; } }
        return (loss, gone);
    }
}

public sealed class PetFrame
{
    public string File { get; set; } = ""; public int Ms { get; set; } = 100;
    /// <summary>start、walk、stop：换到这一帧时，比上一帧往前多少画布像素。朝哪边都写正数。</summary>
    public double Forward { get; set; }
}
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

/// <summary>
/// 按下以后，松手的消息有没有丢。消息里的按键状态只有在收到松手消息时才会更新，所以还要直接问系统。
/// 系统先说已经松开、松手消息还排在后面是正常的；看到松开以后又来了一次更晚的移动，中间却没有松手，才算丢了。时间是毫秒计数，会绕回。
/// </summary>
public sealed class ReleaseWatch
{
    private bool _held; private int? _upAt;
    /// <param name="system">系统此刻是否说主键按着。有的触控和注入输入不会反映在这里，这时只看消息。</param>
    public void Down(bool system) { _held = system; _upAt = null; }
    public bool Lost(bool message, bool system, int moved, int now)
    {
        if (!message) return true;
        if (!_held || system) { _upAt = null; return false; }
        if (_upAt is { } t) return unchecked(moved - t) > 0;
        _upAt = now; return false;
    }
}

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
