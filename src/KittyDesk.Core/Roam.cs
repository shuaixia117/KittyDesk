namespace KittyDesk.Core;

/// <param name="View">在哪个方向的素材里播。</param>
/// <param name="Clip">动作名，或 turns.目标方向。</param>
/// <param name="Loops">走路要走几轮，其余都是一轮。</param>
/// <param name="Entry">从第几帧开始，按步态相位接上一段时用。</param>
public sealed record RoamStep(string View, string Clip, int Loops = 1, int Entry = 0);

/// <summary>
/// 她自己活动：什么时候动、转向哪边、走多远。只用素材里真有的动作：起身、站着或趴着转身、起步、走路、收步、趴下，
/// 首尾姿势接得上才连起来；接不上就不去，不会用直接换图或平移窗口冒充。
/// </summary>
public sealed class Roam(Random? rng = null)
{
    public const string Rise = "rise", Start = "start", Walk = "walk", Stop = "stop", Settle = "settle";
    /// <summary>可选动作，按播放顺序。缺了只是不会自己走，不提醒缺少。</summary>
    public static readonly string[] Actions = [Rise, Start, Walk, Stop, Settle];
    private const double MinRest = 40_000, MaxRest = 130_000, AfterTouch = 25_000; private const int MaxLoops = 12;
    private readonly Random _rng = rng ?? Random.Shared;

    /// <summary>下一次活动最早在什么时候（毫秒，与传入的时钟相同）。</summary>
    public double Due { get; private set; } = double.MaxValue;
    public void Rest(double now) => Due = now + MinRest + _rng.NextDouble() * (MaxRest - MinRest);
    /// <summary>刚被摸过、拖过或说过话，先安静一会儿。</summary>
    public void Disturb(double now) => Due = Math.Max(Due == double.MaxValue ? 0 : Due, now + AfterTouch);

    /// <summary>这些动作会让她往前走。</summary>
    public static bool Moves(string clip) => clip is Start or Walk or Stop;

    // ---- 路线 ----
    /// <summary>
    /// 从 from 的趴姿到 to 的趴姿，步数最少的走法；walks 依次写中途在哪个方向走几轮。接不上时为空。
    /// 每个方向有趴和站两种姿势：起身和趴下连接两者，转身连接相邻方向的同一种姿势，走路从站姿出发、回到站姿。
    /// </summary>
    public static List<RoamStep>? Route(PetPack p, string from, string to, params (string View, int Loops)[] walks) => Route(p, from, to, "front", walks);
    /// <param name="through">掉头时从正面还是背面转过去一样远，写先选哪边。</param>
    public static List<RoamStep>? Route(PetPack p, string from, string to, string through, params (string View, int Loops)[] walks)
    {
        var r = new List<RoamStep>(); var at = (from, false);
        foreach (var (v, n) in walks) { if (Legs(p, v, n) is not { } legs || Path(p, at, b => b == (v, true), through) is not { } go) return null; r.AddRange(go); r.AddRange(legs); at = (v, true); }
        if (Path(p, at, b => b == (to, false), through) is not { } end) return null; r.AddRange(end); return r;
    }

    /// <summary>从 view 的站姿去最近的能趴下的地方。同样近时不走回头路。接不上时为空。</summary>
    public static List<RoamStep>? Down(PetPack p, string view, string? cameFrom = null) => p.Views.Keys.OrderBy(v => v == cameFrom).Select(v => Path(p, (view, true), b => b == (v, false))).Where(x => x is not null).MinBy(x => x!.Count);

    /// <summary>这个方向能走时，走 loops 轮的各段。有起步和收步时可以一轮都不走，只迈开就停。</summary>
    private static List<RoamStep>? Legs(PetPack p, string v, int loops)
    {
        if (v is not ("left" or "right") || !p.Views.TryGetValue(v, out var m) || !m.Has(Walk) || m.Actions[Walk].Travel <= 0 || loops < 0) return null;
        if (!Paced(m)) return loops > 0 ? [new(v, Walk, loops)] : null; if (!m.Has(Start) || !m.Has(Stop)) return null; // 起步或收步坏了，不从站姿直接跳进循环
        return loops > 0 ? [new(v, Start), new(v, Walk, loops), new(v, Stop)] : [new(v, Start), new(v, Stop)];
    }
    private static bool Paced(PetManifest m) => m.Actions.ContainsKey(Start) || m.Actions.ContainsKey(Stop);

    /// <summary>走 loops 轮一共前进多少画布像素，含起步和收步。</summary>
    public static double Length(PetManifest m, int loops) => m.Actions[Walk].Travel * loops + (Paced(m) ? m.Actions[Start].Travel + m.Actions[Stop].Travel : 0);

    private static List<RoamStep>? Path(PetPack p, (string View, bool Up) a, Func<(string, bool), bool> goal, string through = "front")
    {
        var came = new Dictionary<(string, bool), ((string, bool) Prev, RoamStep Step)>(); var q = new Queue<(string View, bool Up)>([a]); (string, bool)? end = null;
        while (end is null && q.TryDequeue(out var n))
        {
            if (goal(n)) { end = n; break; } if (!p.Views.TryGetValue(n.View, out var m)) continue;
            void Go((string, bool) to, string clip) { if (to != a && came.TryAdd(to, (n, new(n.View, clip)))) q.Enqueue(to); }
            foreach (var (d, t) in m.Turns.OrderBy(t => t.Key != through)) if (t.Frames.Count > 0 && t.Standing == n.Up && PetPack.Steps(n.View, d) == 1 && p.Views.ContainsKey(d)) Go((d, n.Up), PetPlayer.TurnPrefix + d);
            if (m.Has(n.Up ? Settle : Rise)) Go((n.View, !n.Up), n.Up ? Settle : Rise);
        }
        if (end is not { } b) return null; var r = new List<RoamStep>(); for (var n = b; n != a; n = came[n].Prev) r.Insert(0, came[n].Step); return r;
    }

    /// <summary>这套素材能不能自己活动。</summary>
    public static bool Possible(PetPack p) => p.Multi && p.Views.Keys.Any(v => p.Views.Keys.Any(o => o != v && Route(p, v, o) is not null) || Route(p, v, v, (v, 1)) is not null);

    // ---- 决定 ----
    /// <param name="from">现在的方向。</param>
    /// <param name="left">左边还能走多远，单位是画布像素。</param>
    /// <param name="right">右边还能走多远。</param>
    /// <returns>第一步从现在的趴姿开始，最后回到趴姿。起步和收步的距离也算在内，不会走出范围。没有合适的去处时为空。</returns>
    public List<RoamStep>? Next(PetPack p, string from, double left, double right)
    {
        var through = _rng.NextDouble() < .7 ? "front" : "back"; // 掉头多半脸朝外，偶尔背过去
        if (_rng.NextDouble() < .6 && Leg(p, left, right, null) is { } one)
        {
            // 有时走过去再走回来一段。
            var d = Length(p.Views[one.View], one.Loops); var back = one.View == "left" ? "right" : "left"; var two = _rng.NextDouble() < .35 ? Leg(p, left + (one.View == "left" ? -d : d), right + (one.View == "left" ? d : -d), back) : null;
            foreach (var walks in two is { } t ? new[] { new[] { one, t }, [one] } : [[one]]) foreach (var to in Facing(p, walks[^1].View)) if (Route(p, from, to, through, walks) is { } r) return r;
        }
        foreach (var to in Facing(p, null)) if (to != from && Route(p, from, to, through) is { Count: > 0 } r) return r;
        return null;
    }

    /// <summary>挑一边和走几轮。哪边空就多往哪边走，不会总挤在角落。</summary>
    private (string View, int Loops)? Leg(PetPack p, double left, double right, string? only)
    {
        var o = new List<(string View, int Min, int Max)>();
        foreach (var (v, room) in new[] { ("left", left), ("right", right) })
        {
            if (only is not null && v != only || Legs(p, v, 1) is not { } legs) continue; var m = p.Views[v]; var min = legs.Count > 1 ? 0 : 1; var max = Math.Min(MaxLoops, (int)Math.Floor((room - Length(m, 0) + 1e-6) / m.Actions[Walk].Travel)); if (max >= min) o.Add((v, min, max));
        }
        if (o.Count == 0) return null; var k = _rng.NextDouble() * o.Sum(x => x.Max + 1); var c = o.First(x => (k -= x.Max + 1) <= 0 || x == o[^1]); return (c.View, _rng.Next(Math.Clamp(2, c.Min, c.Max), c.Max + 1));
    }

    /// <summary>停下来面朝哪边，按这次想去的先后排列。一半多面向人，十次里大约有一次背对。</summary>
    private IEnumerable<string> Facing(PetPack p, string? walked) => p.Views.Keys.OrderByDescending(v => _rng.NextDouble() * (v == walked ? 1.6 : v == "front" ? 2 : 1)).ToList();
}

/// <summary>
/// 一趟走动里她该在哪，单位是物理像素。位移按帧累计、不取整，到摆放时才取整，所以不会越走越偏。
/// 中途被提到别处时从新位置接着走，不回原来的路线。
/// </summary>
public sealed class Footing
{
    private double _run, _from, _shown; private (int Min, int Max)? _keep;
    public bool Walking { get; private set; }
    public void Stand() => Walking = false;

    /// <summary>播放器换到新的一帧。返回到这一帧为止走了多远，画面真的换上时再交给 <see cref="Shown"/>。</summary>
    /// <param name="x">窗口现在的位置，一趟的第一帧从这里算起。</param>
    public double Step(double px, int x) { if (!Walking) { Walking = true; _run = _shown = 0; _from = x; _keep = null; } return _run += px; }

    /// <summary>走到 run 的那一帧已经显示。返回窗口该放在哪；提着的时候跟着手，不动。</summary>
    public int Shown(double run, int x, bool held)
    {
        _shown = run; if (held) { _from = x - run; return x; }
        var at = (int)Math.Round(_from + run); return _keep is { } k ? Math.Clamp(at, k.Min, k.Max) : at;
    }

    /// <summary>被放到了 x。剩下的几步不走出 min 到 max；本来就放在外面的，不会被拉回来。</summary>
    public void MoveTo(int x, int min, int max) { if (!Walking) return; _from = x - _shown; _keep = (Math.Min(x, min), Math.Max(x, max)); }
}
