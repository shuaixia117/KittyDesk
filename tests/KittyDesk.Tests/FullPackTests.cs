namespace KittyDesk.Tests;

public class FullPackTests(SyntheticPack pack) : TempDir, IClassFixture<SyntheticPack>
{
    private string Pets => Path.Combine(Dir, "pets"); private double _now; private readonly List<(double T, string A, int I)> _shown = [];
    private static readonly DateTime When = At("2026-03-02 10:00");
    private PetManifest Load() { var m = PetManifest.Load(pack.Dir); Assert.Empty(m.Validate().Errors); return m; }
    /// <summary>复制一份再改，不动共用的包。</summary>
    private string Copy() { var to = Path.Combine(Dir, "src"); foreach (var f in Directory.GetFiles(pack.Dir, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(pack.Dir, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t); } return to; }
    private PetPlayer Player(PetManifest m) { var p = new PetPlayer(m, () => _now, new(1)); p.FrameShown += (a, i) => _shown.Add((_now, a, i)); p.SetActive(true); return p; }
    private void Run(PetPlayer p, double ms) { var end = _now + ms; while (p.NextDue is { } d && d <= end) { _now = Math.Max(_now, d); p.Tick(); } _now = end; }

    // ---- 整包导入 ----
    /// <summary>任何完整素材包都要满足的条件。帧数和坐标以包里的清单为准。</summary>
    private PetManifest CheckImport(string source)
    {
        var r = PetImport.Import(source, Pets, When); Assert.Empty(r.Errors); Assert.Empty(r.Warnings); Assert.Empty(r.Log);
        var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); var (e, w) = m.Validate(); Assert.Empty(e); Assert.Empty(w); Assert.Null(PetImport.WhyUnusable(m));
        Assert.All(PetManifest.KnownActions, a => Assert.Equal(a, m.Resolve(a))); Assert.InRange(m.Anchor.Y, m.BodyHeight, m.CanvasHeight); Assert.InRange(m.Foot.X, .2, .8);
        Assert.All(m.Actions.Values.SelectMany(a => a.Frames).Select(f => f.File).Distinct(), f => Assert.Equal((m.CanvasWidth, m.CanvasHeight, true), PngFile.Check(Path.Combine(m.Dir, f)))); return m;
    }
    private static (int, int, int) Size(PetManifest m) { var f = m.Actions.Values.SelectMany(a => a.Frames).Select(x => x.File).ToList(); return (m.Actions.Count, f.Count, f.Distinct().Count()); }
    [Fact] public void 完整包导入并重新加载_内容不丢()
    {
        var m = CheckImport(pack.Dir); Assert.Equal((17, 410, 311), Size(m)); Assert.Equal(312, Directory.GetFiles(m.Dir, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(("right", 896, 544, 360, 462d, 448d), (m.Facing, m.CanvasWidth, m.CanvasHeight, m.BodyHeight, m.Anchor.X, m.Anchor.Y));
        Assert.Equal(4, m.Actions["pounce"].ContactFrame); Assert.Equal(m.Actions["watch"].Frames[0].File, m.Actions["pounce"].Frames[^1].File);
        Assert.Equal((244d, 192d, 273d, 205d), m.Actions["belly"].Zones!.Belly is { } b ? (b.X, b.Y, b.W, b.H) : default); Assert.Equal(238, m.Actions["carry"].Zones!.Mouth!.Y); Assert.Equal(247, m.Actions["idle"].Zones!.Mouth!.Y);
    }
    [RealPackFact] public void 真实素材包导入并重新加载() => CheckImport(RealPackFactAttribute.Path!);
    /// <summary>规范里的清单、表格和程序三者一致，照着文档做的包能直接导入。</summary>
    [Fact] public void 制作规范里的清单可直接导入_且与表格一致()
    {
        var doc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "real-asset-spec.md")).ReplaceLineEndings("\n"); var s = Copy(); var at = doc.IndexOf("```json\n") + 8; File.WriteAllText(Path.Combine(s, "pet.json"), doc[at..doc.IndexOf("\n```", at)]);
        var m = CheckImport(s); Assert.Equal((17, 410, 311), Size(m)); Assert.Equal(PetManifest.KnownActions.Order(), m.Actions.Keys.Order());
        var rows = doc.Split('\n').Where(l => l.StartsWith("| `")).Select(l => l.Split('|', StringSplitOptions.TrimEntries)).ToList();
        foreach (var (id, a) in m.Actions)
        {
            var t = rows.First(r => r[1] == $"`{id}`" && r.Length == 10); Assert.Equal((a.Frames.Count, a.Frames.Sum(f => f.Ms), a.Loop ? "循环" : "一次"), (int.Parse(t[3]), int.Parse(t[5]), t[7])); Assert.Equal(a.Frames.Count * 1000.0 / a.Frames.Sum(f => f.Ms), double.Parse(t[4]), .006);
            Assert.Equal(a.RestMs is { } q ? $"{q[0]}–{q[1]}" : "—", t[8]); var own = a.Frames.Select(f => f.File).Where(f => f.Contains($"/{id}/")).Distinct().Count(); Assert.Equal(own, int.Parse(rows.First(r => r[1] == $"`{id}`" && r.Length == 8 && r[2] != "").ElementAt(6)));
        }
    }
    [Fact] public void 调色板图没有透明信息时要提醒()
    { var s = Copy(); File.WriteAllBytes(Path.Combine(s, "frames/petHead/005.png"), SyntheticPack.IndexedPng(896, 544, 0, false)); var r = PetImport.Import(s, Pets, When); Assert.NotNull(r.Id); Assert.Single(r.Warnings, w => w.Contains("透明")); }

    // ---- 缺帧可以跳过，坏图要拒绝。分级规则见 PackToleranceTests ----
    [Theory, InlineData(new[] { 1 }, 3), InlineData(new[] { 0, 2 }, 2), InlineData(new[] { 9 }, 4)]
    public void 扑球缺帧后_触球仍对着原来那张图(int[] missing, int expected)
    {
        var s = Copy(); foreach (var i in missing) File.Delete(Path.Combine(s, $"frames/pounce/{i:000}.png"));
        var r = PetImport.Import(s, Pets, When); Assert.NotNull(r.Id); Assert.Contains($"缺 {missing.Length}/18", Assert.Single(r.Warnings));
        var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); m.Validate(); m.Validate(); var a = m.Actions["pounce"]; Assert.Equal(expected, a.ContactFrame);
        Assert.Equal("frames/pounce/004.png", a.Frames[a.ContactFrame].File);
    }
    [Fact] public void 清单里的空条目也不让触球错位()
    {
        File.WriteAllText(Path.Combine(Dir, "pet.json"), """{"canvasWidth":64,"canvasHeight":64,"actions":{"idle":{"frames":[{"file":"a.png"}]},"pounce":{"contactFrame":2,"frames":[{"file":"a.png"},null,{"file":"b.png"}]}}}""");
        File.WriteAllText(Path.Combine(Dir, "a.png"), ""); File.WriteAllText(Path.Combine(Dir, "b.png"), ""); var m = PetManifest.Load(Dir); m.Validate(); var a = m.Actions["pounce"]; Assert.Equal("b.png", a.Frames[a.ContactFrame].File);
    }
    [Theory, InlineData("损坏"), InlineData("尺寸")]
    public void 坏图拒绝整包_之前导入的猫不受影响(string kind)
    {
        var old = PetImport.Import(pack.Dir, Pets, When).Id!; var s = Copy(); var f = Path.Combine(s, "frames/lieDown/009.png");
        if (kind == "尺寸") File.WriteAllBytes(f, SyntheticPack.IndexedPng(895, 544, 1)); else { var b = File.ReadAllBytes(f); b[^40] ^= 0x55; File.WriteAllBytes(f, b); }
        var r = PetImport.Import(s, Pets, When); Assert.Null(r.Id); Assert.Single(r.Errors, e => e.Contains("lieDown/009.png")); Assert.Equal([old], Directory.GetFileSystemEntries(Pets).Select(Path.GetFileName)); Assert.True(PetImport.IsUsable(PetManifest.Load(Path.Combine(Pets, old))));
    }

    // ---- 互动时序 ----
    [Fact] public void 摸头完整播一次_连点不重来()
    {
        var p = Player(Load()); Run(p, 100); var t0 = _now; Assert.True(p.Interact("petHead")); for (var i = 0; i < 9; i++) { Run(p, 200); Assert.False(p.Interact("petHead")); }
        Run(p, 300); Assert.Equal("idle", p.Current); var s = _shown.Where(x => x.A == "petHead").ToList(); Assert.Equal(Enumerable.Range(0, 39), s.Select(x => x.I)); Assert.Equal(2015, _shown.First(x => x.T > t0 && x.A == "idle").T - t0, 3);
    }
    [Fact] public void 侧躺_揉肚子_翻回全流程()
    {
        var p = Player(Load()); p.RevealBelly(); Run(p, 500); Assert.False(p.Interact("petHead")); Assert.Equal("lieDown", p.Current); Assert.Equal(Zone.Body, GestureRecognizer.Hit(p.Zones, 660, 190, p.BellyUp, false));
        Run(p, 530); Assert.Equal("belly", p.Current); Assert.Equal(Zone.Belly, GestureRecognizer.Hit(p.Zones, 380, 294, true, false));
        Assert.True(p.Interact("bellyRub")); Run(p, 1000); Assert.False(p.Interact("bellyRub")); Run(p, 1250); Assert.Equal(("belly", true), (p.Current, p.BellyUp));
        Run(p, 12500); Assert.Equal(("idle", false), (p.Current, p.BellyUp)); Assert.Contains(_shown, x => x.A == "rollBack");
    }
    [Fact] public void 叼信时信封位置取自叼信动作_摸头后仍回到叼信()
    { var p = Player(Load()); p.SetMood(false, false, true); Assert.Equal(("carry", 662d, 238d), (p.Current, p.Zones!.Mouth!.X, p.Zones.Mouth.Y)); Assert.True(p.Interact("petHead")); Assert.Equal(247, p.Zones!.Mouth!.Y); Run(p, 2100); Assert.Equal("carry", p.Current); }
    [Fact] public void 面朝右时玩球能走完_触球在第185毫秒()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            _shown.Clear(); var m = Load(); var p = Player(m); p.Playing = true; var paw = m.Actions["pounce"].Zones!.Paw!; double k = 140.0 / 360, x = (paw.X + paw.W + 30) * k, floor = m.Anchor.Y * k;
            var s = new PlaySession(new Ball { X = x, Y = floor - 90, Left = x - 8 - Ball.Radius, Right = 896 * k + 200, Top = floor - 230, Floor = floor }, x, 1, new(seed), .831); var last = PlayPhase.Done; var ended = false; var at = new List<double>(); var start = 0.0;
            p.FrameShown += (a, i) => { if (a == "pounce" && i == 4) { var vx = s.Ball.Vx; if (s.Contact()) { Assert.True(s.Ball.Vx > 0 && s.Ball.Vx != vx); at.Add(_now - start); } } };
            void Sync() { if (last == s.Phase) return; last = s.Phase; if (last == PlayPhase.Watch) p.Sustain("watch"); else if (last == PlayPhase.Crouch) p.Sustain("crouch"); else if (last == PlayPhase.Pounce) { start = _now; p.Once("pounce", () => { s.PounceEnded(); Sync(); }); } else ended = true; }
            s.Throw(); Sync(); for (var t = 0; t < 40_000 && !ended; t += 30) { Run(p, 30); s.Update(.03); Sync(); } Assert.True(ended, $"seed {seed}"); Assert.NotEmpty(at); Assert.All(at, t => Assert.Equal(185, t, 3.0));
        }
    }

    // ---- 预解码与缓存 ----
    [Theory, InlineData("watch", "pounce"), InlineData("belly", "bellyRub"), InlineData("belly", "rollBack"), InlineData("idle", "petHead")]
    public void 提前准备接下来会用到的动作(string now, string next)
    {
        var m = Load(); var p = Player(m); if (now == "watch") { p.Playing = true; p.Sustain("watch"); } else if (now == "belly") p.RevealBelly();
        var up = p.Upcoming.SelectMany(a => a.Frames).Select(f => f.File).ToHashSet(); Assert.All(m.Actions[next].Frames, f => Assert.Contains(f.File, up));
    }
    [Fact] public void 缓存装满时_不会把马上要用的挤掉又重新解码()
    {
        // 200% 缩放、猫高 140：每帧约 1.1 MB，预算只放得下全部素材的一小部分。
        var m = Load(); var p = Player(m); long bytes = 697 * 423 * 4; var c = new FrameCache<object>(FrameCache<object>.DefaultBudget); var decoded = 0; var clip = -1; var late = 0;
        void Pump() { if (clip != p.Serial) { clip = p.Serial; c.Clip = [.. p.Action.Frames.Select(f => f.File)]; } c.Position = p.Index; for (var n = 0; n < 3; n++) { if (c.Missing(bytes, p.Upcoming.SelectMany(a => a.Frames).Select(f => f.File)) is not [var f, ..]) break; c.Put(f, f, bytes); decoded++; } if (c.Get(p.Action.Frames[p.Index].File) is null) late++; }
        void Play(double ms) { for (var t = 0.0; t < ms; t += 20) { Run(p, 20); Pump(); } }
        Play(2000); p.Interact("petHead"); Play(2200); p.Interact("lookUp"); Play(1800); p.Interact("stretch"); Play(2300);
        decoded = 0; p.RevealBelly(); Play(1200); var lie = decoded; p.Interact("bellyRub"); Play(2400); p.EndBelly(); Play(1200);
        Assert.True(lie <= 90, $"侧躺期间解码 {lie} 帧"); // 侧躺、露肚子、揉肚子合计 76 张
        Assert.True(decoded <= 130, $"整个流程解码 {decoded} 帧"); Assert.Equal(0, late);
    }

    // ---- 触球要等画面真的上屏 ----
    [Fact] public void 图片还没解码好时_不提前触球()
    {
        var g = new FrameGate(); var got = new List<int>(); g.Presented += (_, i) => got.Add(i);
        g.Due("pounce", 0, 1); g.OnScreen(0); g.Due("pounce", 3, 1); g.Due("pounce", 4, 1); Assert.Equal([0], got);
        g.Due("pounce", 5, 1); g.OnScreen(3); Assert.Equal([0, 3], got); g.OnScreen(5); Assert.Equal([0, 3, 4, 5], got); g.OnScreen(5); Assert.Equal(4, got.Count);
    }
    [Theory, InlineData(5), InlineData(30), InlineData(86), InlineData(150)]
    public void 解码再慢画面也会前进_触球不早于爪子画面(int decodeMs)
    {
        var m = Load(); var p = Player(m); p.Playing = true; var c = new FrameCache<object>(FrameCache<object>.DefaultBudget); var g = new FrameGate(); string? busy = null; double ready = 0, contact = -1; int clip = -1, shown = -1, images = 0;
        p.FrameShown += (a, i) => g.Due(a, i, p.Serial); g.Presented += (a, i) => { if (a == "pounce" && i == 4) { Assert.True(shown >= 4); contact = _now; } };
        var ended = false; p.Once("pounce", () => { ended = true; p.Rest(); }); var t0 = _now;
        while (!ended)
        {
            Run(p, 1); if (ended) break; if (clip != p.Serial) { clip = p.Serial; shown = -1; c.Clip = [.. p.Action.Frames.Select(f => f.File)]; }
            c.Position = p.Index; if (busy is not null && _now >= ready) { c.Put(busy, busy, 295_000); busy = null; }
            if (c.Latest(shown) is { } b) { if (b.Index != shown) images++; shown = b.Index; g.OnScreen(b.Index); }
            if (busy is null && c.Missing(295_000, p.Upcoming.SelectMany(a => a.Frames).Select(f => f.File)) is [var f, ..]) { busy = f; ready = _now + decodeMs; }
        }
        Assert.True(images >= Math.Min(17, 831 / decodeMs - 2), $"只换了 {images} 次画面"); Assert.InRange(contact - t0, 185, 185 + 2 * decodeMs + 60);
    }
    [Fact] public void 循环回到开头时_不显示上一轮的帧()
    { var c = new FrameCache<string>(1000) { Clip = ["a", "b", "c"] }; c.Put("c", "c", 1); c.Put("a", "a", 1); c.Position = 2; Assert.Equal((2, "c"), c.Latest(0)); c.Position = 1; Assert.Equal((0, "a"), c.Latest(-1)); Assert.Null(c.Latest(0)); }
    [Fact] public void 动作已经换了_旧动作没上屏的帧作废()
    { var g = new FrameGate(); var got = new List<string>(); g.Presented += (a, i) => got.Add(a + i); g.Due("pounce", 4, 1); g.Due("watch", 0, 2); g.OnScreen(4); g.OnScreen(0); Assert.Equal(["watch0"], got); }
    [Fact] public void 解码线程不低于普通优先级_仿真占满CPU时也能分到时间()
    { using var done = new ManualResetEventSlim(); var pr = ThreadPriority.Lowest; using var l = new FrameLoader<string>(a => a()); l.Reset(f => { pr = Thread.CurrentThread.Priority; done.Set(); return f; }); l.Request(["a"]); Assert.True(done.Wait(3000)); Assert.Equal(ThreadPriority.Normal, pr); }

    // ---- 缩小 ----
    private static byte[] Fill(int w, int h, Func<int, int, (byte B, byte G, byte R, byte A)> f) { var p = new byte[w * h * 4]; for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) { var c = f(x, y); p[(y * w + x) * 4] = c.B; p[(y * w + x) * 4 + 1] = c.G; p[(y * w + x) * 4 + 2] = c.R; p[(y * w + x) * 4 + 3] = c.A; } return p; }
    [Fact] public void 缩小时细毛不丢_边缘不发黑()
    {
        var d = new byte[32 * 32 * 4]; Pixels.Downscale(Fill(64, 64, (x, y) => (x + y) % 2 == 0 ? ((byte)0, (byte)0, (byte)0, (byte)255) : ((byte)255, (byte)255, (byte)255, (byte)255)), 64, 64, d, 32, 32);
        Assert.All(Enumerable.Range(0, 1024), i => { Assert.InRange(d[i * 4], 127, 128); Assert.Equal(255, d[i * 4 + 3]); });
        Pixels.Downscale(Fill(64, 64, (x, _) => x % 2 == 0 ? default : ((byte)240, (byte)240, (byte)240, (byte)255)), 64, 64, d, 32, 32);
        Assert.All(Enumerable.Range(0, 1024), i => { Assert.InRange(d[i * 4 + 3], 127, 128); Assert.InRange(d[i * 4] * 255.0 / d[i * 4 + 3], 238, 242); });
    }
    [Fact] public void 缩小到非整数倍时_纯色不变_总量守恒()
    {
        var d = new byte[349 * 212 * 4]; Pixels.Downscale(Fill(896, 544, (_, _) => (10, 20, 30, 255)), 896, 544, d, 349, 212); Assert.All(Enumerable.Range(0, 349 * 212), i => Assert.Equal((10, 20, 30, 255), (d[i * 4], d[i * 4 + 1], d[i * 4 + 2], d[i * 4 + 3])));
        Pixels.Downscale(Fill(896, 544, (x, y) => x is > 300 and < 420 && y is > 200 and < 333 ? ((byte)200, (byte)200, (byte)200, (byte)255) : default), 896, 544, d, 349, 212);
        double sum = 0; for (var i = 3; i < d.Length; i += 4) sum += d[i]; Assert.Equal(119.0 * 132 * 255 / (896 * 544), sum / (349 * 212), .05);
    }
    [Fact] public void 尺寸相同时原样复制() { var s = Fill(8, 6, (x, y) => ((byte)x, (byte)y, (byte)(x + y), 255)); var d = new byte[s.Length]; Pixels.Downscale(s, 8, 6, d, 8, 6); Assert.Equal(s, d); }

    [Fact] public void 气泡按耳尖实际高度定位() { Assert.Equal(88, Load().HeadTop); Assert.Equal((544 - 360) * .65, new PetManifest { CanvasHeight = 544, BodyHeight = 360 }.HeadTop, 6); }
}
