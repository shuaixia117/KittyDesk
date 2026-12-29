namespace KittyDesk.Core;

/// <summary>
/// 播放状态机：决定现在是哪个动作、第几帧、下一次什么时候变。不认识窗口和图片，时间由外部给，便于测试。
/// 动作只有两种播法：Sustain 是静息姿态，一直循环；Once 播一轮就结束，与素材里写没写 loop 无关。
/// </summary>
public sealed class PetPlayer(PetManifest manifest, Func<double> clock, Random? rng = null)
{
    private const double ReducedHoldMs = 1100, StillMs = 4000, BellyMs = 12000, MaxLagMs = 250;
    private const int MaxChain = 4;
    private readonly Random _rng = rng ?? Random.Shared;
    private PetManifest _m = manifest;
    private Action? _done; private bool _active, _sustain, _dozing, _carrying; private int _chain, _rounds = 1; private double _carry; private double? _from; private Func<int, Action?>? _exit;
    private double? _frameDue, _restDue, _bellyDue;

    /// <summary>每一帧都会通知，包括迟到时补上的帧。玩球靠它对上爪子碰到球的那一帧。</summary>
    public event Action<string, int>? FrameShown;
    /// <summary>画面或下一次计时有变化。</summary>
    public event Action? Changed;

    public string Current { get; private set; } = "idle";
    public PetAction Action { get; private set; } = new();
    public int Index { get; private set; }
    /// <summary>每次开始一个动作加一。</summary>
    public int Serial { get; private set; }
    public bool BellyUp { get; private set; }
    public bool Playing { get; set; }
    /// <summary>正在自己活动：起身、转身、走路或趴下。</summary>
    public bool Touring { get; private set; }
    /// <summary>自己活动时，换到现在这一帧前进了多少画布像素。朝哪边都是正数。</summary>
    public double Forward { get; private set; }
    /// <summary>这一段接着上一段的姿势，不需要淡化。</summary>
    public bool Joined { get; private set; }
    public bool Reduced { get; private set; }
    public bool CanPlayBall => _m.Resolve("pounce") != "idle";
    /// <summary>可以换方向：窗口可见，处在静息姿态，没有侧躺、转身或玩球。</summary>
    public bool AtRest => _active && _sustain && !BellyUp && !Playing && Current == _m.Resolve(Base);
    /// <summary>可以为了借用别的方向的动作离开。比静息多一种：眨眼、动耳朵、摆尾尖随时能打断，与不用换方向时的反应一致。</summary>
    public bool CanLeave => AtRest || _active && !BellyUp && !Playing && !_sustain && Current is "blink" or "ear" or "tail";
    public double? NextDue => new[] { _frameDue, _restDue, _bellyDue }.Min();

    /// <summary>正在播的动作播完这一轮就结束，不会再从头循环。</summary>
    public bool LastRound => !_sustain && _rounds <= 1;

    /// <summary>当前情形下接下来可能播放的动作，按需要的先后排列，供提前解码。</summary>
    public IEnumerable<PetAction> Upcoming => (Playing ? ["watch", "crouch", "pounce", Base] : Touring ? [Base] : BellyUp ? ["belly", "bellyRub", "rollBack", "idle"] : new[] { Base, "petHead" }).Select(Of);

    /// <summary>动作没写点击区时沿用同一姿势的点击区；睡着和翻身时姿势不同，不借用。</summary>
    public Zones? Zones => Action.Zones ?? (Touring ? null : BellyUp ? Of("belly").Zones : Current is "sleep" or "rollBack" || Current.StartsWith(TurnPrefix) ? null : Of("idle").Zones);

    private PetAction Of(string name) => _m.Actions[_m.Resolve(name)];
    private string Base => _carrying ? "carry" : BellyUp ? "belly" : _dozing ? "sleep" : "idle";
    public const string TurnPrefix = "turns.";
    private bool Turning => !_sustain && (Touring || Current is "lieDown" or "rollBack" || Current.StartsWith(TurnPrefix));

    public void SetManifest(PetManifest m) { var on = _active; SetActive(false); _m = m; SetActive(on); }

    public void SetActive(bool on)
    {
        _active = on; _frameDue = _restDue = _bellyDue = null; _done = null; BellyUp = Touring = false;
        if (on) Start(_m.Resolve(Base), true, null); else Changed?.Invoke();
    }

    public void SetMood(bool dozing, bool reduced, bool carrying)
    {
        var restyle = Reduced != reduced; var same = !restyle && _dozing == dozing && _carrying == carrying;
        (_dozing, Reduced, _carrying) = (dozing, reduced, carrying);
        if (same || !_active || BellyUp || Playing || !_sustain) return;
        if (restyle) Start(_m.Resolve(Base), true, null); else Rest();
    }

    /// <summary>回到当前该有的静息姿态。已经在这个姿态就不动。</summary>
    public void Rest() => Sustain(Base);

    /// <summary>停在预览的循环动作上时回到静息姿态，不打断正在播的一次性动作和玩球。</summary>
    public void Settle() { if (_sustain && !Playing) Rest(); }

    /// <summary>播转身动画，播完回调。没有素材、减少动态或正在做别的动作时返回 false。</summary>
    public bool Turn(string to, Action done)
    {
        if (!CanLeave || Reduced || !_m.Turns.TryGetValue(to, out var a) || a.Frames.Count == 0 || a.Standing) return false;
        Touring = Joined = false; Begin(TurnPrefix + to, a, false, done); return true;
    }

    // ---- 换到清单 m 之后最先显示哪张图，供切换前先解码。每个入口都要与它实际怎么开始播一致，否则会闪出别的姿势 ----
    /// <summary>静息姿态。</summary>
    public string First(PetManifest m) => First(m, Base, true);
    public string First(PetManifest m, string action, bool sustain) { var id = m.Resolve(action); var a = m.Actions[id]; return a.Frames[Entry(id, a, sustain)].File; }
    /// <summary>对应 <see cref="Preview"/>：循环动作从头播，一次性动作在减少动态时停在代表姿势。</summary>
    public string FirstOfPreview(PetManifest m, string action) => First(m, action, m.Actions[m.Resolve(action)].Loop);
    /// <summary>对应 <see cref="RevealBelly"/>：先侧躺再露肚子，要的是侧躺的首帧。减少动态或没有侧躺时才直接是露肚子。</summary>
    public string FirstOfReveal(PetManifest m) => Reduced || !m.Has("lieDown") ? First(m, "belly", true) : First(m, "lieDown", false);

    /// <summary>自己活动中的一段，播 loops 轮后回调。不算静息，也不接受触摸反应；用别的方式开始动作就算中断，不再回调。</summary>
    /// <param name="entry">从第几帧开始，用于按步态相位接上一段。</param>
    /// <param name="joined">首帧接着上一段的末帧。</param>
    public void Tour(string clip, int loops, Action done, int entry = 0, bool joined = true)
    {
        if (!_active) return; var a = clip.StartsWith(TurnPrefix) ? _m.Turns[clip[TurnPrefix.Length..]] : _m.Actions[clip];
        Touring = true; Joined = joined; Begin(clip, a, false, done, Math.Clamp(entry, 0, a.Frames.Count - 1)); _rounds = loops;
    }

    /// <summary>不再继续循环，播完这一轮就结束。每一帧播完先问一次 exit，它给出接法时马上转过去。</summary>
    public void Leave(Func<int, Action?>? exit) { if (Touring) (_exit, _rounds) = (exit, 1); }

    public void Sustain(string name)
    {
        if (!_active) return;
        var a = _m.Resolve(name);
        if (_sustain && Current == a) return;
        Start(a, true, null);
    }

    /// <summary>播一轮后回调。没有素材、窗口隐藏时立即回调，等待它的流程不会卡住。</summary>
    public void Once(string name, Action? done)
    {
        if (!_active) { done?.Invoke(); return; }
        var a = _m.Resolve(name);
        if (a == "idle") { if (done is null) Rest(); else done(); return; }
        _chain = 0; Start(a, false, done);
    }

    /// <summary>
    /// 对互动作出反应，返回是否真的有反应。素材缺到只剩静息姿态时忽略；同一个反应没播完时不从头再来。
    /// touch 表示来自鼠标，侧躺和翻身途中不打断。
    /// </summary>
    public bool Interact(string name, bool touch = true)
    {
        if (!_active) return false;
        if (BellyUp && _bellyDue is not null) _bellyDue = clock() + BellyMs;
        var a = _m.Resolve(name);
        if (a == "idle" || a == _m.Resolve(Base) || !_sustain && Current == a || touch && Turning) return false;
        _chain = 0; Start(a, false, null); return true;
    }

    /// <summary>设置页预览：循环动作持续播放，直到点“回到平时”。</summary>
    public void Preview(string name) { var a = _m.Resolve(name); if (a == "idle") Rest(); else if (_m.Actions[a].Loop) Sustain(a); else Once(a, Rest); }

    /// <summary>侧躺露肚子。减少动态时不播翻身，直接换成露肚子的姿态；翻回同理。</summary>
    public void RevealBelly()
    {
        if (!_active || BellyUp || Turning || _m.Resolve("belly") == "idle") return;
        BellyUp = true; _bellyDue = clock() + BellyMs; if (Reduced) Sustain("belly"); else Once("lieDown", () => Sustain("belly"));
    }

    public void EndBelly() { if (!BellyUp) return; BellyUp = false; _bellyDue = null; if (Reduced) Rest(); else Once("rollBack", Rest); }

    private void Start(string resolved, bool sustain, Action? done) { Touring = Joined = false; Begin(resolved, _m.Actions[resolved], sustain, done); }

    // 减少动态：只切到代表姿势，停一下就回去。翻身的中间帧不是能停住的姿势，用最后一帧。
    private int Entry(string id, PetAction a, bool sustain) => !Reduced || sustain ? 0 : id is "lieDown" or "rollBack" ? a.Frames.Count - 1 : a.Frames.Count / 2;

    private void Begin(string id, PetAction a, bool sustain, Action? done, int? entry = null)
    {
        Current = id; Action = a; _sustain = sustain; _done = done; _rounds = 1; _frameDue = _restDue = null; Index = entry ?? Entry(id, a, sustain); _exit = null;
        // 自己活动的各段首尾相接，按原定时刻往下排，不因为计时器迟到而拖慢。
        var at = Touring && _from is { } t ? t : clock(); _from = null; Forward = Touring ? _carry + (a.Paced ? a.Frames[Index].Forward : 0) : 0; _carry = 0;
        var s = ++Serial; Show(); if (s != Serial) return;
        Schedule(at); Changed?.Invoke();
    }

    private void Show() => FrameShown?.Invoke(Current, Index);

    private void Schedule(double from)
    {
        if (Reduced) { if (!_sustain) _frameDue = from + ReducedHoldMs; }
        else if (_sustain && Action.Frames.Count == 1) _restDue = from + StillMs;
        else _frameDue = from + Action.Frames[Index].Ms;
    }

    /// <summary>到点后调用。计时器迟到时按原定时刻推进，节奏不会越拖越慢；迟到太久（例如睡眠）就从现在接着播。</summary>
    public void Tick()
    {
        var n = clock();
        if (_bellyDue <= n) { _bellyDue = n + BellyMs; if (BellyUp && _sustain) EndBelly(); }
        if (_restDue <= n) { _restDue = null; Ambient(); }
        while (_frameDue is { } due && due <= n) { _frameDue = null; Advance(n - due > MaxLagMs ? n : due); }
        Changed?.Invoke();
    }

    private void Advance(double at)
    {
        _from = null; if (Touring) { _from = at; if (_exit?.Invoke(Index) is { } go) { _exit = null; go(); return; } }
        if (!_sustain && (Reduced || Index + 1 >= Action.Frames.Count && --_rounds <= 0)) { if (Touring) _carry = Even(Index); Finish(); return; }
        var wrapped = Index + 1 >= Action.Frames.Count; Forward = Touring ? Even(Index) : 0; Index = wrapped ? 0 : Index + 1; if (Touring && Action.Paced) Forward = Action.Frames[Index].Forward;
        var s = Serial; Show(); if (s != Serial) return;
        if (wrapped && _sustain && RestRange() is { } r) _restDue = at + _rng.Next(r.Min, r.Max + 1);
        else _frameDue = at + Action.Frames[Index].Ms;
    }

    /// <summary>只写了 stride 的匀速走路：播完第 i 帧走了多少。首帧就是站姿，最后一帧那一步要到下一段才迈完。</summary>
    private double Even(int i) => Current == Roam.Walk && !Action.Paced ? Action.Stride * Action.Frames[i].Ms / Action.Frames.Sum(f => f.Ms) : 0;

    /// <summary>静息动作两轮之间的停顿。用一次性动作顶替时没有写停顿，给一个默认值，避免连着重复。</summary>
    private (int Min, int Max)? RestRange()
    {
        if (Action.RestMs is { Length: 2 } r) { int a = Math.Clamp(r[0], 200, 600_000), b = Math.Clamp(r[1], 200, 600_000); return (Math.Min(a, b), Math.Max(a, b)); }
        return Action.Loop ? null : (2500, 6000);
    }

    private void Finish()
    {
        var d = _done; _done = null;
        if (d is not null) { d(); return; }
        var next = Action.Next is { } n ? _m.Resolve(n) : "idle";
        if (next == "idle" || next == _m.Resolve(Base) || next == Current || ++_chain > MaxChain) Start(_m.Resolve(Base), true, null);
        else Start(next, false, null);
    }

    /// <summary>静止一会儿后，要么再呼吸一轮，要么眨眼、动耳朵、摆尾尖。</summary>
    private void Ambient()
    {
        if (Current == "idle" && Base == "idle" && !Playing && _rng.NextDouble() < .62)
        {
            var pick = new[] { "blink", "blink", "ear", "tail" }[_rng.Next(4)];
            if (_m.Resolve(pick) == pick) { _chain = 0; Start(pick, false, null); return; }
        }
        Index = 0; Schedule(clock());
    }
}
