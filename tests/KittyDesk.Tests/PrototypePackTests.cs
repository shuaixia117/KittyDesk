namespace KittyDesk.Tests;

/// <summary>四动作原型包走真实的导入、重新加载和播放。它不满足完整 17 动作包的验收，也不应该被当成那种包。</summary>
public class PrototypePackTests(PrototypePack pack) : TempDir, IClassFixture<PrototypePack>
{
    private string Pets => Path.Combine(Dir, "pets"); private double _now; private readonly List<(double T, string A, int I)> _shown = [];
    private PetManifest Load(string? from = null)
    {
        var r = PetImport.Import(from ?? pack.Dir, Pets, At("2026-03-02 10:00")); Assert.Empty(r.Errors);
        var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); Assert.Null(PetImport.WhyUnusable(m)); return m;
    }
    private PetPlayer Player(PetManifest m, bool reduced = false) { var p = new PetPlayer(m, () => _now, new(1)); p.SetMood(false, reduced, false); p.FrameShown += (a, i) => _shown.Add((_now, a, i)); p.SetActive(true); return p; }
    private void Run(PetPlayer p, double ms) { var end = _now + ms; while (p.NextDue is { } d && d <= end) { _now = Math.Max(_now, d); p.Tick(); } _now = end; }
    /// <summary>与 PetWindow 相同的换算：窗口里的点先除以比例，再判断点击区。</summary>
    private static Gesture Click(PetPlayer p, GestureRecognizer g, double k, double cx, double cy, double t) { var z = GestureRecognizer.Hit(p.Zones, cx * k / k, cy * k / k, p.BellyUp, false); g.Down(z, cx * k, cy * k); return g.Up(t); }

    [Fact] public void 导入后规格不变_只提醒缺少的动作()
    {
        var r = PetImport.Import(pack.Dir, Pets, At("2026-03-02 10:00")); Assert.Empty(r.Errors); Assert.Empty(r.Log); Assert.Equal(13, r.Warnings.Count); Assert.All(r.Warnings, w => Assert.Contains("还没有素材", w));
        var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); Assert.Null(PetImport.WhyUnusable(m)); Assert.Equal((true, 576, 480, 403, "left", 257d, 438d), (m.Prototype, m.CanvasWidth, m.CanvasHeight, m.BodyHeight, m.Facing, m.Anchor.X, m.Anchor.Y));
        Assert.Equal(PrototypePack.Specs.OrderBy(s => s.Id), m.Actions.Select(a => (a.Key, a.Value.Frames.Count)).OrderBy(s => s.Key)); Assert.All(m.Actions.Values, a => Assert.Equal([62, 63], a.Frames.Take(2).Select(f => f.Ms)));
        Assert.Equal(241, Directory.GetFiles(m.Dir, "*", SearchOption.AllDirectories).Length); Assert.Equal((576, 480, true), PngFile.Check(Path.Combine(m.Dir, "idle/095.png")));
    }

    [Theory, InlineData("petHead", 48, 3000), InlineData("paw", 40, 2500), InlineData("stretch", 56, 3500)]
    public void 三个动作各完整播一次_再从头待机(string act, int frames, double ms)
    {
        var p = Player(Load()); Run(p, 700); var t0 = _now; _shown.Clear(); Assert.True(p.Interact(act, act != "stretch"));
        for (var i = 0; i < 10; i++) { Run(p, 150); Assert.False(p.Interact(act)); } Run(p, ms);
        var s = _shown.Where(x => x.A == act).ToList(); Assert.Equal(Enumerable.Range(0, frames), s.Select(x => x.I)); var back = _shown.First(x => x.A == "idle"); Assert.Equal((0, ms), (back.I, back.T - t0)); Assert.Equal("idle", p.Current);
    }
    [Fact] public void 待机循环_帧长准确且不漂移()
    { var p = Player(Load()); Run(p, 60_000); Assert.Equal(11, _shown.Count(x => x.I == 0)); Assert.All(_shown.Where(x => x.I == 0), x => Assert.Equal(0, x.T % 6000, 6)); Assert.DoesNotContain(_shown, x => x.A != "idle"); }

    [Theory, InlineData(90), InlineData(140), InlineData(280)]
    public void 点头和点爪_各种大小都对得上(double height)
    {
        var m = Load(); var p = Player(m); var g = new GestureRecognizer(); var k = height / m.BodyHeight;
        Assert.Equal(Gesture.PetHead, Click(p, g, k, 165, 145, 0)); Assert.True(p.Interact("petHead")); Assert.NotNull(p.Zones!.Head); // 摸头时没写点击区，沿用待机的
        Run(p, 3100); Assert.Equal(Gesture.PawTap, Click(p, g, k, 185, 405, _now)); Assert.True(p.Interact("paw")); Run(p, 2600); Assert.Equal("idle", p.Current);
    }
    [Theory, InlineData(1), InlineData(1.25), InlineData(1.5), InlineData(2)]
    public void 脚底锚点踩在任务栏上沿_缩放后不动(double scale)
    {
        var m = Load(); var mon = new MonitorInfo("A", new(0, 0, 2560, 1600), new(0, 0, 2560, 1540), scale, true); PxRect at = default;
        foreach (var h in new[] { 140.0, 90, 280, 150 })
        {
            var k = h / m.BodyHeight * scale; int w = (int)(576 * k), hh = (int)(480 * k); at = at == default ? ScreenMath.Restore(null, w, hh, [mon], m.Foot) : ScreenMath.KeepFoot(at, m.Foot, w, hh, m.Foot, mon);
            Assert.InRange(at.Y + at.H * 438 / 480.0, 1539, 1541);
        }
    }

    [Fact] public void 没有素材的互动一律忽略_不重播待机()
    {
        var p = Player(Load()); Run(p, 2000); var (serial, index) = (p.Serial, p.Index);
        foreach (var a in PetManifest.KnownActions.Except(PrototypePack.Specs.Select(s => s.Id))) { Assert.False(p.Interact(a, a.Length % 2 == 0)); p.Preview(a); }
        p.RevealBelly(); p.EndBelly(); p.SetMood(true, false, false); p.SetMood(false, false, true); p.SetMood(false, false, false); var done = 0; foreach (var a in new[] { "lieDown", "rollBack", "pounce" }) p.Once(a, () => done++);
        Assert.Equal((serial, index, false, 3), (p.Serial, p.Index, p.BellyUp, done)); Assert.False(p.CanPlayBall); Run(p, 125); Assert.Equal(index + 2, p.Index);
    }
    [Theory, InlineData("petHead", 24), InlineData("paw", 20), InlineData("stretch", 28)]
    public void 减少动态_只停在一张代表姿势(string act, int pose)
    {
        var p = Player(Load(), true); Run(p, 30_000); Assert.Single(_shown); Assert.Null(p.NextDue);
        _shown.Clear(); Assert.True(p.Interact(act)); Run(p, 5000); Assert.Equal([(act, pose), ("idle", 0)], _shown.Select(x => (x.A, x.I))); Assert.Null(p.NextDue);
    }
    [Fact] public void 播放途中开关减少动态_都能回到待机()
    {
        var p = Player(Load()); p.Interact("stretch"); Run(p, 500); p.SetMood(false, true, false); Run(p, 200); Assert.Equal("idle", p.Current); Assert.Null(p.NextDue);
        p.Interact("paw"); Run(p, 300); p.SetMood(false, false, false); Run(p, 3000); Assert.Equal("idle", p.Current); Assert.NotNull(p.NextDue);
    }

    /// <summary>猫高 280、缩放 200% 时整段待机约 101 MB，超出缓存预算。仍应大部分命中，只补解少数几帧。</summary>
    [Theory, InlineData(200, 167, 0), InlineData(576, 480, 12)]
    public void 九十六帧待机循环播放时_不反复重新解码(int w, int h, int perLoop)
    {
        var m = Load(); var c = new FrameCache<string>(FrameCache<string>.DefaultBudget) { Clip = [.. m.Actions["idle"].Frames.Select(f => f.File)] }; long size = w * h * 4; var decoded = 0; void Fill() { while (c.Missing(size, []) is { Count: > 0 } need) { c.Put(need[0], need[0], size); decoded++; } }
        for (var loop = 0; loop < 4; loop++) { if (loop == 1) decoded = 0; for (var i = 0; i < 96; i++) { c.Position = i; Fill(); Assert.NotNull(c.Get(c.Clip[i])); } } Assert.InRange(decoded / 3.0, 0, perLoop); Assert.True(c.Bytes <= c.Budget);
    }
}

public class LocalPrototypePackTests : TempDir
{
    /// <summary>在本机检查自己的原型包：先设置环境变量 KITTY_PROTOTYPE。只要求能导入、能播、能回到待机，不要求 17 个动作。</summary>
    [LocalPackFact("KITTY_PROTOTYPE")] public void 本机原型包导入并播放()
    {
        var r = PetImport.Import(Environment.GetEnvironmentVariable("KITTY_PROTOTYPE")!, Dir, At("2026-03-02 10:00")); Assert.Empty(r.Errors); var m = PetManifest.Load(Path.Combine(Dir, r.Id!)); Assert.Null(PetImport.WhyUnusable(m));
        double now = 0; var p = new PetPlayer(m, () => now, new(1)); p.SetActive(true);
        foreach (var a in m.Actions.Where(a => a.Key != "idle" && a.Value.Frames.Count > 0).Select(a => a.Key)) { p.Once(a, null); for (var end = now + 60_000; p.NextDue is { } d && d < end && p.Current != "idle";) { now = Math.Max(now, d); p.Tick(); } Assert.True(p.Current == "idle", a); }
    }
}
