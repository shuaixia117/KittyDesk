namespace KittyDesk.Tests;

/// <summary>播放状态机。时间由测试推进，不需要桌面环境。</summary>
public class PetPlayerTests
{
    private double _now; private readonly List<(string A, int I)> _shown = [];

    private static PetAction Act(int frames, bool loop = false, string? next = null, int ms = 100, int[]? rest = null, Zones? zones = null) =>
        new() { Loop = loop, Next = next, RestMs = rest, Zones = zones, Frames = [.. Enumerable.Range(0, frames).Select(i => new PetFrame { File = $"{i}.png", Ms = ms })] };
    private static PetManifest Pack(params (string, PetAction)[] acts)
    { var m = new PetManifest { CanvasWidth = 100, CanvasHeight = 100, BodyHeight = 80 }; m.Actions["idle"] = Act(4, true); foreach (var (k, a) in acts) m.Actions[k] = a; return m; }
    private PetPlayer Player(PetManifest m, bool reduced = false)
    { var p = new PetPlayer(m, () => _now, new(1)); p.FrameShown += (a, i) => _shown.Add((a, i)); p.SetMood(false, reduced, false); p.SetActive(true); return p; }
    private void Run(PetPlayer p, double ms) { var end = _now + ms; while (p.NextDue is { } d && d <= end) { _now = Math.Max(_now, d); p.Tick(); } _now = end; }

    // ---- 缺动作时忽略互动 ----
    [Theory, InlineData("petHead"), InlineData("paw"), InlineData("lookUp"), InlineData("bellyRub"), InlineData("stretch"), InlineData("blink"), InlineData("lieDown")]
    public void 只有待机时_互动被忽略且待机不重播(string name)
    {
        var p = Player(Pack()); Run(p, 250); var (i, serial) = (p.Index, p.Serial); Assert.Equal(2, i);
        Assert.False(p.Interact(name)); Assert.Equal((i, serial, "idle"), (p.Index, p.Serial, p.Current));
    }
    [Fact] public void 替代动作不是待机时照常播放()
    { var p = Player(Pack(("blink", Act(3)))); Assert.True(p.Interact("petHead")); Assert.Equal("blink", p.Current); Run(p, 400); Assert.Equal("idle", p.Current); }
    [Fact] public void 揉肚子缺素材时不重播露肚子()
    { var p = Player(Pack(("belly", Act(6, true)))); p.RevealBelly(); Run(p, 250); var s = p.Serial; Assert.False(p.Interact("bellyRub")); Assert.Equal(("belly", s), (p.Current, p.Serial)); }

    // ---- 重复触摸 ----
    [Fact] public void 摸头播放一次_连点不从头开始_播完可再摸()
    {
        var p = Player(Pack(("petHead", Act(10, next: "idle")))); Assert.True(p.Interact("petHead"));
        for (var i = 0; i < 5; i++) { Run(p, 150); Assert.False(p.Interact("petHead")); }
        Assert.Equal(7, p.Index); Run(p, 260); Assert.Equal("idle", p.Current);
        Assert.Equal(Enumerable.Range(0, 10), _shown.Where(x => x.A == "petHead").Select(x => x.I)); Assert.True(p.Interact("petHead"));
    }
    [Fact] public void 侧躺和翻身途中不被摸头打断()
    {
        var p = Player(Pack(("petHead", Act(5)), ("lieDown", Act(5)), ("belly", Act(2, true)), ("rollBack", Act(5))));
        p.RevealBelly(); Run(p, 150); Assert.False(p.Interact("petHead")); Run(p, 400); Assert.Equal("belly", p.Current);
        p.EndBelly(); Run(p, 150); Assert.False(p.Interact("petHead")); Assert.Equal("rollBack", p.Current); Run(p, 400); Assert.Equal("idle", p.Current);
    }

    // ---- 等动画结束的流程 ----
    public static TheoryData<string, string> Ends() { var d = new TheoryData<string, string>(); foreach (var a in new[] { "pounce", "lieDown", "rollBack" }) foreach (var k in new[] { "missing", "loop", "single", "normal" }) d.Add(a, k); return d; }
    [Theory, MemberData(nameof(Ends))]
    public void 等待结束的回调一定会来且只来一次(string name, string kind)
    {
        var m = Pack(); if (kind != "missing") m.Actions[name] = Act(kind == "single" ? 1 : 5, kind != "normal", rest: kind == "loop" ? [3000, 6000] : null);
        var p = Player(m); var n = 0; p.Once(name, () => { n++; p.Rest(); }); Run(p, 1000); Assert.Equal(1, n); Run(p, 30000); Assert.Equal(1, n); Assert.Equal("idle", p.Current);
    }
    [Theory, InlineData("missing"), InlineData("loop")]
    public void 侧躺全流程能走完(string kind)
    {
        var m = Pack(("belly", Act(4, true))); if (kind == "loop") { m.Actions["lieDown"] = Act(5, true); m.Actions["rollBack"] = Act(5, true); }
        var p = Player(m); p.RevealBelly(); Run(p, 700); Assert.Equal(("belly", true), (p.Current, p.BellyUp));
        p.EndBelly(); Run(p, 700); Assert.Equal(("idle", false), (p.Current, p.BellyUp));
        p.RevealBelly(); Run(p, 15000); Assert.Equal(("idle", false), (p.Current, p.BellyUp)); // 没人理会时自己翻回来
    }
    [Fact] public void 没有露肚子素材时不进入侧躺()
    { var p = Player(Pack(("lieDown", Act(5)))); var s = p.Serial; p.RevealBelly(); Assert.Equal((false, s, "idle"), (p.BellyUp, p.Serial, p.Current)); }
    [Fact] public void 循环写法的摸头也只播一轮()
    { var p = Player(Pack(("petHead", Act(5, true)))); p.Interact("petHead"); Run(p, 600); Assert.Equal("idle", p.Current); }
    [Fact] public void 结束动作互相指向时会回到待机()
    { var p = Player(Pack(("petHead", Act(2, next: "blink")), ("blink", Act(2, next: "petHead")))); p.Interact("petHead"); Run(p, 3000); Assert.Equal("idle", p.Current); }
    [Fact] public void 缺扑球动作时不能开始玩球()
    { Assert.False(Player(Pack(("watch", Act(2, true)))).CanPlayBall); Assert.True(Player(Pack(("pounce", Act(2)))).CanPlayBall); }

    // ---- 静息 ----
    [Fact] public void 叼信没有素材时_替代动作之间有停顿()
    { var p = Player(Pack(("lookUp", Act(5)))); p.SetMood(false, false, true); Run(p, 20000); Assert.InRange(_shown.Count(x => x is ("lookUp", 1)), 1, 9); }
    [Fact] public void 停顿范围写反也不出错() { var p = Player(Pack(("idle", Act(3, true, rest: [6000, 2500])))); Run(p, 60000); Assert.Equal("idle", p.Current); }
    [Fact] public void 睡眠很久后不追赶旧帧() { var p = Player(Pack()); _now += 8 * 3600_000; var n = _shown.Count; p.Tick(); Assert.True(_shown.Count - n <= 5); Assert.True(p.NextDue > _now); }
    [Fact] public void 帧时长不因计时器迟到而累积变慢()
    { var p = Player(Pack(("petHead", Act(40, ms: 42)))); p.Interact("petHead"); var t0 = _now; while (p.Current == "petHead") { _now = p.NextDue!.Value + 10; p.Tick(); } Assert.InRange(_now - t0, 1680, 1720); }
    [Fact] public void 减少动态_只切代表姿势_待机不计时()
    { var p = Player(Pack(("petHead", Act(10))), true); Assert.Null(p.NextDue); Assert.True(p.Interact("petHead")); Assert.Equal(5, p.Index); Run(p, 1200); Assert.Equal("idle", p.Current); Assert.Null(p.NextDue); }
    [Fact] public void 减少动态_侧躺直接到露肚子_翻回直接到待机()
    {
        var p = Player(Pack(("lieDown", Act(9)), ("belly", Act(4, true)), ("bellyRub", Act(8)), ("rollBack", Act(9))), true); _shown.Clear();
        p.RevealBelly(); Assert.Equal(("belly", 0, true), (p.Current, p.Index, p.BellyUp)); Run(p, 3000); Assert.Equal(("belly", 0), (p.Current, p.Index));
        p.EndBelly(); Assert.Equal(("idle", 0, false), (p.Current, p.Index, p.BellyUp)); Assert.DoesNotContain(_shown, x => x.A is "lieDown" or "rollBack");
        p.RevealBelly(); Run(p, 13000); Assert.Equal(("idle", false), (p.Current, p.BellyUp)); Assert.DoesNotContain(_shown, x => x.A is "lieDown" or "rollBack");
    }
    [Theory, InlineData("lieDown"), InlineData("rollBack")]
    public void 减少动态_预览侧躺和翻回时停在最后一帧(string a)
    { var p = Player(Pack((a, Act(9)), ("belly", Act(4, true))), true); p.Preview(a); Assert.Equal((a, 8), (p.Current, p.Index)); Run(p, 1200); Assert.Equal("idle", p.Current); }
    [Fact] public void 隐藏后停止计时_恢复后回到待机()
    { var p = Player(Pack(("petHead", Act(10)))); p.Interact("petHead"); p.SetActive(false); Assert.Null(p.NextDue); Assert.False(p.Interact("petHead")); p.SetActive(true); Assert.Equal("idle", p.Current); Assert.NotNull(p.NextDue); }
    [Fact] public void 动作没写点击区时沿用待机的_侧躺除外()
    {
        var z = new Zones { Head = new() { W = 10, H = 10 } }; var m = Pack(("petHead", Act(5)), ("lieDown", Act(5)), ("belly", Act(2, true))); m.Actions["idle"].Zones = z;
        var p = Player(m); p.Interact("petHead"); Assert.Same(z, p.Zones); Run(p, 600); p.RevealBelly(); Assert.Null(p.Zones);
    }

    // ---- 玩球独立超时 ----
    [Fact] public void 扑球回调不来时玩球也会自己结束()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var s = new PlaySession(new Ball { X = 250, Y = 100, Left = 0, Right = 320, Top = 0, Floor = 220 }, 240, -1, new(seed)); s.Throw(); var t = 0.0; var pounced = false;
            for (; t < 60 && s.Phase != PlayPhase.Done; t += 0.033) { s.Update(0.033); pounced |= s.Phase == PlayPhase.Pounce; }
            Assert.True(pounced); Assert.True(t < 40, $"seed {seed}: {t:0}s, {s.Phase}");
        }
    }
    [Fact] public void 扑球写成循环时玩球能完整走完()
    {
        var p = Player(Pack(("watch", Act(4, true)), ("crouch", Act(5, true)), ("pounce", Act(7, true, ms: 75)))); p.Playing = true;
        var s = new PlaySession(new Ball { X = 250, Y = 100, Left = 0, Right = 320, Top = 0, Floor = 220 }, 240, -1, new(3)); var ended = false; var last = PlayPhase.Done;
        p.FrameShown += (a, i) => { if (a == "pounce" && i == 3) s.Contact(); };
        void Sync() { if (last == s.Phase) return; last = s.Phase; if (last == PlayPhase.Watch) p.Sustain("watch"); else if (last == PlayPhase.Crouch) p.Sustain("crouch"); else if (last == PlayPhase.Pounce) p.Once("pounce", () => { s.PounceEnded(); Sync(); }); else ended = true; }
        s.Throw(); Sync(); for (var t = 0; t < 40_000 && !ended; t += 30) { Run(p, 30); s.Update(.03); Sync(); }
        Assert.True(ended); Assert.InRange(s.Bats, 1, 8);
    }
}
