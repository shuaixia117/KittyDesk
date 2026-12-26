namespace KittyDesk.Tests;

/// <summary>缺帧分级：少量跳过、严重或缺触球帧时停用该动作、待机不可用或清单读不懂时拒绝整包。</summary>
public class PackToleranceTests(SyntheticPack pack) : TempDir, IClassFixture<SyntheticPack>
{
    private string Pets => Path.Combine(Dir, "pets"); private static readonly DateTime When = At("2026-03-02 10:00"); private double _now;
    private string Copy() { var to = Path.Combine(Dir, "src"); foreach (var f in Directory.GetFiles(pack.Dir, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(pack.Dir, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t); } return to; }
    private string Without(string action, params int[] frames) { var s = Copy(); foreach (var i in frames) File.Delete(Path.Combine(s, $"frames/{action}/{i:000}.png")); return s; }
    private (PetManifest M, ImportResult R) Import(string s) { var r = PetImport.Import(s, Pets, When); Assert.NotNull(r.Id); var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); Assert.Empty(m.Validate().Errors); return (m, r); }
    private PetPlayer Player(PetManifest m) { var p = new PetPlayer(m, () => _now, new(1)); p.SetActive(true); return p; }
    private void Run(PetPlayer p, double ms) { var end = _now + ms; while (p.NextDue is { } d && d <= end) { _now = Math.Max(_now, d); p.Tick(); } _now = end; }

    // ---- 少量缺帧：跳过并提醒 ----
    [Theory, InlineData(new[] { 7 }), InlineData(new[] { 7, 8, 9 }), InlineData(new[] { 3, 9, 15, 21, 27, 33 })]
    public void 少量缺帧_跳过并提醒_动作照常(int[] missing)
    {
        var (m, r) = Import(Without("petHead", missing)); Assert.Equal(("petHead", 39 - missing.Length), (m.Resolve("petHead"), m.Actions["petHead"].Frames.Count));
        var w = Assert.Single(r.Warnings); Assert.Contains($"缺 {missing.Length}/39", w); Assert.Contains($"petHead/{missing[0]:000}.png", w);
        Assert.Contains(r.Log, l => l.StartsWith("跳过 petHead") && l.Contains($"petHead/{missing[0]:000}.png")); Assert.True(Player(m).Interact("petHead"));
    }
    [Fact] public void 只有两帧的动作缺一帧_仍算少量()
    { Assert.False(FrameLoss.Of(new[] { true, false }, false, null).Severe); Assert.True(FrameLoss.Of(new[] { false, false }, false, null).Severe); }

    // ---- 连续或大量缺帧：停用动作 ----
    [Theory, InlineData(new[] { 10, 11, 12, 13 }), InlineData(new[] { 2, 5, 8, 11, 14, 17, 20, 23 })]
    public void 连续或大量缺帧_停用动作_回到待机(int[] missing)
    {
        var (m, r) = Import(Without("stretch", missing)); Assert.Equal("idle", m.Resolve("stretch")); Assert.NotNull(m.Actions["stretch"].Disabled);
        Assert.Contains(r.Warnings, w => w.StartsWith("stretch") && w.Contains("停用")); Assert.DoesNotContain(r.Warnings, w => w.Contains("还没有素材")); Assert.Contains(r.Log, l => l.StartsWith("停用 stretch"));
        var p = Player(m); var s = p.Serial; Assert.False(p.Interact("stretch")); p.Preview("stretch"); Assert.Equal(("idle", s), (p.Current, p.Serial)); Assert.True(p.Interact("petHead"));
    }
    [Theory, InlineData(false, new[] { 0, 1, 8, 9 }, false), InlineData(true, new[] { 0, 1, 18, 19 }, true), InlineData(false, new[] { 4, 5, 6 }, false), InlineData(false, new[] { 4, 5, 6, 7 }, true)]
    public void 连续张数_循环动作首尾相接也算连续(bool loop, int[] missing, bool severe)
    { var n = loop ? 20 : 40; Assert.Equal(severe, FrameLoss.Of([.. Enumerable.Range(0, n).Select(i => !missing.Contains(i))], loop, null).Severe); }
    [Theory, InlineData("lieDown"), InlineData("belly"), InlineData("bellyRub")]
    public void 侧躺各环节被停用_流程仍能走完并回到待机(string bad)
    {
        var (m, _) = Import(Without(bad, [.. Enumerable.Range(4, 6)])); var p = Player(m); p.RevealBelly(); Run(p, 1500);
        Assert.Equal(bad == "belly" ? ("idle", false) : ("belly", true), (p.Current, p.BellyUp)); if (bad == "bellyRub") Assert.False(p.Interact("bellyRub")); Run(p, 16000); Assert.Equal(("idle", false), (p.Current, p.BellyUp));
    }

    // ---- 触球帧缺失：不能玩球 ----
    [Fact] public void 触球帧缺失_停用扑球_不能玩球_其他动作不受影响()
    {
        var (m, r) = Import(Without("pounce", 4)); Assert.False(Player(m).CanPlayBall); Assert.Equal("watch", m.Resolve("watch"));
        Assert.Contains(r.Warnings, w => w.StartsWith("pounce") && w.Contains("触球帧")); Assert.Contains(r.Log, l => l.StartsWith("停用 pounce") && l.Contains("触球帧") && l.Contains("pounce/004.png"));
    }
    [Theory, InlineData(18), InlineData(-1)]
    public void 触球序号超出范围_同样停用(int contact)
    { var s = Copy(); var j = Path.Combine(s, "pet.json"); File.WriteAllText(j, File.ReadAllText(j).Replace("\"contactFrame\":4", $"\"contactFrame\":{contact}")); var (m, r) = Import(s); Assert.False(Player(m).CanPlayBall); Assert.Contains(r.Log, l => l.Contains("contactFrame")); }
    [Fact] public void 简写的扑球动作_触球序号不丢()
    {
        var s = Path.Combine(Dir, "p"); Directory.CreateDirectory(Path.Combine(s, "p")); File.WriteAllText(Path.Combine(s, "pet.json"), """{"canvasWidth":64,"canvasHeight":64,"actions":{"idle":{"frames":[{"file":"p/000.png"}]},"pounce":{"pattern":"p/{n}.png","count":8,"contactFrame":4}}}""");
        for (var i = 0; i < 8; i++) if (i != 1) File.WriteAllText(Path.Combine(s, $"p/{i:000}.png"), ""); var m = PetManifest.Load(s); m.Validate(); var a = m.Actions["pounce"]; Assert.Equal((7, "p/004.png"), (a.Frames.Count, a.Frames[a.ContactFrame].File));
    }

    // ---- 待机不可用、清单读不懂：拒绝整包 ----
    [Theory, InlineData(0, 15), InlineData(5, 4)]
    public void 待机缺失或缺得太多_拒绝整包(int from, int count)
    { var r = PetImport.Import(Without("idle", [.. Enumerable.Range(from, count)]), Pets, When); Assert.Null(r.Id); Assert.Contains(r.Errors, e => e.Contains("idle")); Assert.Contains(r.Log, l => l.StartsWith("拒绝") && l.Contains("idle")); Assert.False(Directory.Exists(Pets)); }
    [Fact] public void 待机少一张_来回播时算两帧_仍可使用() { var (m, r) = Import(Without("idle", 7)); Assert.Equal(27, m.Actions["idle"].Frames.Count); Assert.Single(r.Warnings); }
    [Fact] public void 清单语法错误_拒绝并指出行号()
    { var s = Copy(); File.WriteAllText(Path.Combine(s, "pet.json"), "{\n  \"canvasWidth\": 896,\n  \"canvasHeight\": oops\n}"); var r = PetImport.Import(s, Pets, When); Assert.Null(r.Id); Assert.Contains(r.Errors, e => e.Contains("第 3 行")); Assert.Contains(r.Log, l => l.StartsWith("拒绝") && l.Contains("第 3 行")); }
    [Fact] public void 清单类型写错_拒绝并指出位置()
    { var s = Copy(); var j = Path.Combine(s, "pet.json"); File.WriteAllText(j, File.ReadAllText(j).Replace("\"canvasWidth\":896", "\"canvasWidth\":\"宽\"")); var r = PetImport.Import(s, Pets, When); Assert.Null(r.Id); Assert.Contains(r.Errors, e => e.Contains("canvasWidth")); }

    // ---- 安装之后 ----
    [Fact] public void 重复检查结果一致_停用原因不丢()
    { var (m, _) = Import(Without("pounce", 4)); var a = m.Validate().Warnings; var b = m.Validate().Warnings; Assert.Equal(a, b); Assert.Contains(b, w => w.Contains("1/18")); }
    [Fact] public void 安装后文件丢失_按同样规则降级()
    {
        var (m, r) = Import(Copy()); Assert.Empty(r.Warnings); for (var i = 5; i < 12; i++) File.Delete(Path.Combine(m.Dir, $"frames/bellyRub/{i:000}.png"));
        var x = PetManifest.Load(m.Dir); Assert.Null(PetImport.WhyUnusable(x)); Assert.Equal("belly", x.Resolve("bellyRub")); Assert.Contains(x.Log, l => l.StartsWith("停用 bellyRub"));
        for (var i = 0; i < 15; i++) File.Delete(Path.Combine(m.Dir, $"frames/idle/{i:000}.png")); Assert.Contains("idle", PetImport.WhyUnusable(PetManifest.Load(m.Dir)));
    }
    [Fact] public void 完整包没有任何日志() => Assert.Empty(Import(Copy()).R.Log);
    [Fact] public void 日志不含本机路径() { var (_, r) = Import(Without("pounce", 4, 9)); Assert.All(r.Log, l => Assert.DoesNotContain(Dir, l)); }
}
