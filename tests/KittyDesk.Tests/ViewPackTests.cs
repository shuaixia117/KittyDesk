using System.Text.Json.Nodes;
namespace KittyDesk.Tests;

/// <summary>多视角包：导入、站位和切换时序。包由 <see cref="ViewPack"/> 临时生成。</summary>
public class ViewPackTests(SmallViewPack pack) : TempDir, IClassFixture<SmallViewPack>
{
    private string Pets => Path.Combine(Dir, "pets"); private static readonly DateTime When = At("2026-03-02 10:00"); private int _copies;
    private string Copy() { var to = Path.Combine(Dir, "src" + ++_copies); foreach (var f in Directory.GetFiles(pack.Dir, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(pack.Dir, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t); } return to; }
    private static void Json(string file, Action<JsonNode> edit) { var j = JsonNode.Parse(File.ReadAllText(file))!; edit(j); File.WriteAllText(file, j.ToJsonString()); }
    private PetPack Installed(string? from = null) { var r = PetImport.Import(from ?? pack.Dir, Pets, When); Assert.Empty(r.Errors); var p = PetPack.Load(Path.Combine(Pets, r.Id!)); Assert.Null(PetImport.WhyUnusable(p)); return p; }

    /// <summary>代替窗口：记下请求的图，由测试决定什么时候备好；其余与 PetWindow 的接法相同。每次换方向都核对换上的图就是播放器接下来要显示的那张。</summary>
    private sealed class Rig
    {
        public double Now; public readonly PetPlayer P; public readonly ViewSwitcher<string> V; /// <summary>屏幕上的图。</summary>
        public string? Screen; public PetManifest Shown = null!; public readonly List<string> Missing = [], Log = []; public readonly List<(string Dir, string File, Action<bool> Ready)> Asked = []; public readonly List<string> Cuts = []; public bool Auto = true; public readonly List<string> Seen = [];
        public Rig(PetPack pack, string? view = null, bool reduced = false)
        {
            P = new(pack.Views[pack.Default], () => Now, new(1)); V = new(P, (m, f, ready) => { var name = Path.GetFileName(m.Dir) + "/" + f; void Done(bool ok) => ready(ok ? name : null); if (Auto) Done(File.Exists(Path.Combine(m.Dir, f))); else Asked.Add((Path.GetFileName(m.Dir), f, Done)); },
                (m, pic, start) => { Shown = m; start(); Screen = pic; Cuts.Add(pic); Assert.Equal(Playing, pic); });
            V.SetPack(pack, view); Shown = V.Manifest; P.SetManifest(Shown); P.SetMood(false, reduced, false); V.Missing += Missing.Add; V.Switched += (v, t) => Log.Add(v + (t ? " 转身" : " 直接")); P.Changed += V.Pump; P.FrameShown += (a, i) => { Seen.Add($"{Path.GetFileName(Shown.Dir)}/{a}/{i}"); Screen = $"{Path.GetFileName(Shown.Dir)}/{P.Action.Frames[i].File}"; }; P.SetActive(true);
        }
        public void Run(double ms) { var end = Now + ms; while (P.NextDue is { } d && d <= end) { Now = Math.Max(Now, d); P.Tick(); } Now = end; }
        private string Playing => $"{Path.GetFileName(Shown.Dir)}/{P.Action.Frames[P.Index].File}";
        public bool Interact(string a, bool touch = true) => V.Borrow(a, m => P.First(m, a, false), () => P.Interact(a, touch)) || P.Interact(a, touch);
        public void Preview(string a) { if (!V.Borrow(a, m => P.FirstOfPreview(m, a), () => P.Preview(a))) P.Preview(a); }
        public void Reveal() { if (!V.Borrow("belly", P.FirstOfReveal, P.RevealBelly)) P.RevealBelly(); }
        public string At => $"{V.Current}:{P.Current}";
    }

    // ---- 导入 ----
    [Fact] public void 四个方向各自保留画布_锚点_点击区和道具位置()
    {
        var r = PetImport.Import(pack.Dir, Pets, When); Assert.Empty(r.Errors); Assert.Empty(r.Log); Assert.All(r.Warnings, w => Assert.Contains("还没有素材", w)); Assert.DoesNotContain(r.Warnings, w => w.StartsWith("paw") || w.StartsWith("petHead")); // 有一个方向有就不提醒
        var p = PetPack.Load(Path.Combine(Pets, r.Id!)); Assert.Null(PetImport.WhyUnusable(p)); Assert.True(p.Multi); Assert.Equal("front", p.Default); Assert.Equal(PetPack.Directions.Order(), p.Views.Keys.Order());
        foreach (var c in ViewPack.Cams) { var m = p.Views[c.View]; Assert.Equal((c.W / 4, c.H / 4), (m.CanvasWidth, m.CanvasHeight)); Assert.Equal((Math.Round(c.Ax / 4.0), Math.Round(c.Ay / 4.0)), (m.Anchor.X, m.Anchor.Y)); Assert.NotNull(m.Actions["idle"].Zones!.Head); }
        Assert.Null(p.Views["back"].Actions["idle"].Zones!.Mouth); Assert.Null(p.Views["back"].Actions["idle"].Zones!.Paw); Assert.Null(p.Views["right"].Actions["idle"].Zones!.Paw); Assert.NotNull(p.Views["left"].Actions["idle"].Zones!.Paw);
        Assert.True(p.Views["left"].Actions["idle"].Zones!.Head!.X < p.Views["left"].Anchor.X && p.Views["right"].Actions["idle"].Zones!.Head!.X > p.Views["right"].Anchor.X);
    }
    [Fact] public void 文档里的示例清单可以直接用()
    {
        var doc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "pet-assets.md")).ReplaceLineEndings("\n"); doc = doc[doc.IndexOf("## 多个方向")..]; string Next() { var at = doc.IndexOf("```json\n") + 8; var t = doc[at..doc.IndexOf("\n```", at)]; doc = doc[(at + t.Length)..]; return t; }
        var s = Copy(); File.WriteAllText(Path.Combine(s, "pet.json"), Next()); var turns = JsonNode.Parse(Next())!["turns"]!.DeepClone(); Json(Path.Combine(s, "front/pet.json"), j => j["turns"] = turns);
        Directory.CreateDirectory(Path.Combine(s, "front/turn-left")); for (var i = 0; i < 2; i++) File.Copy(Path.Combine(s, "front/idle/000.png"), Path.Combine(s, $"front/turn-left/{i:000}.png"));
        var g = new Rig(Installed(s)); Assert.Equal(4, g.V.Pack.Views.Count); g.V.Select("left"); g.Run(120); Assert.Equal(["left 转身"], g.Log);
    }
    [Fact] public void 每个方向的文件夹也能单独导入()
    { var r = PetImport.Import(Path.Combine(pack.Dir, "left"), Pets, When); Assert.NotNull(r.Id); var p = PetPack.Load(Path.Combine(Pets, r.Id!)); Assert.False(p.Multi); Assert.Equal("", p.Default); }

    [Fact] public void 缺一个方向的文件夹_其余方向照常()
    {
        var s = Copy(); Directory.Delete(Path.Combine(s, "back"), true); var r = PetImport.Import(s, Pets, When); Assert.NotNull(r.Id); Assert.Contains(r.Warnings, w => w.StartsWith("back") && w.Contains("已停用")); Assert.Contains(r.Log, l => l.Contains("back"));
        var g = new Rig(PetPack.Load(Path.Combine(Pets, r.Id!))); g.Run(100); var (serial, at) = (g.P.Serial, g.P.Index); Assert.False(g.V.Select("back")); Assert.Equal(["back"], g.Missing); Assert.Equal(("front", serial, at), (g.V.Current, g.P.Serial, g.P.Index)); Assert.True(g.V.Select("left"));
    }
    public static TheoryData<string, Action<string>, string> Bad => new()
    {
        { "坏图", s => { var f = Path.Combine(s, "right/idle/002.png"); var b = File.ReadAllBytes(f); b[^30] ^= 0x55; File.WriteAllBytes(f, b); }, "right · idle/002.png" }, { "尺寸不符", s => File.Copy(Path.Combine(s, "left/idle/000.png"), Path.Combine(s, "back/idle/001.png"), true), "back · idle/001.png" },
        { "左右放反", s => Json(Path.Combine(s, "right/pet.json"), j => j["facing"] = "left"), "right" }, { "清单读不懂", s => File.WriteAllText(Path.Combine(s, "back/pet.json"), "{"), "back：pet.json 读不懂" }, { "待机缺失", s => Directory.Delete(Path.Combine(s, "back/idle"), true), "back · idle" },
        { "指向外面", s => Json(Path.Combine(s, "pet.json"), j => j["views"]!["back"] = "../back"), "back" }, { "指向自己", s => Json(Path.Combine(s, "pet.json"), j => j["views"]!["back"] = "."), "back" }, { "套娃", s => File.Copy(Path.Combine(s, "pet.json"), Path.Combine(s, "back/pet.json"), true), "back" },
        { "外层写动作", s => Json(Path.Combine(s, "pet.json"), j => j["actions"] = new JsonObject { ["idle"] = new JsonObject() }), "actions" }, { "空索引", s => Json(Path.Combine(s, "pet.json"), j => j["views"] = new JsonObject()), "没有一个方向" },
    };
    [Theory, MemberData(nameof(Bad))] public void 索引或某个方向有错_整包拒绝并指明方向(string _, Action<string> spoil, string expect)
    { var s = Copy(); spoil(s); var r = PetImport.Import(s, Pets, When); Assert.Null(r.Id); Assert.Contains(r.Errors, e => e.Contains(expect)); Assert.False(Directory.Exists(Pets) && Directory.EnumerateFileSystemEntries(Pets).Any()); }

    [Fact] public void 安装后某个方向坏了_启动时只去掉它()
    {
        var p = Installed(); File.Delete(Path.Combine(p.Dir, "front/pet.json")); File.WriteAllText(Path.Combine(p.Dir, "back/idle/000.png"), "x"); File.WriteAllText(Path.Combine(p.Dir, "right/pet.json"), "{");
        var q = PetPack.Load(p.Dir); Assert.Null(PetImport.WhyUnusable(q)); Assert.Equal(["left"], q.Views.Keys); Assert.Equal("left", q.Default); foreach (var d in new[] { "front", "back", "right" }) Assert.Contains(q.Log, l => l.Contains(d)); Assert.All(q.Log, l => Assert.DoesNotContain(Dir, l));
        File.WriteAllText(Path.Combine(p.Dir, "left/idle/000.png"), "x"); Assert.NotNull(PetImport.WhyUnusable(PetPack.Load(p.Dir)));
    }
    [Fact] public void 多余的文件不会被带进来()
    { var s = Copy(); File.WriteAllText(Path.Combine(s, "back/原片.txt"), ""); File.Copy(Path.Combine(s, "back/idle/000.png"), Path.Combine(s, "多余.png")); var p = Installed(s); var used = p.Views.Values.Sum(m => m.Actions.Values.SelectMany(a => a.Frames).Select(f => f.File).Distinct().Count()); Assert.Equal(used + 5, Directory.GetFiles(p.Dir, "*", SearchOption.AllDirectories).Length); }

    // ---- 站位 ----
    public static TheoryData<double, double> Sizes() { var d = new TheoryData<double, double>(); foreach (var s in new[] { 1, 1.25, 1.5, 1.75, 2 }) foreach (var h in new[] { 90.0, 140, 210, 280 }) d.Add(s, h); return d; }
    [Theory, MemberData(nameof(Sizes))] public void 切换方向_窗口不动_脚底在屏幕上不动(double scale, double height)
    {
        var p = Installed(); var st = new Stage([.. p.Views.Values], height); var mon = new MonitorInfo("A", new(0, 0, 2560, 1600), new(0, 0, 2560, 1540), scale, true); var r = ScreenMath.Restore(null, (int)(st.Width * scale), (int)(st.Height * scale), [mon], st.Foot);
        foreach (var m in p.Views.Values)
        {
            var (x, y) = st.Offset(m); var (w, h) = st.Size(m); var k = height / m.BodyHeight; Assert.True(x + w <= st.Width + 1e-6 && y + h <= st.Height + 1e-6);
            // 画布放到窗口里时按物理像素取整，与系统排版一致
            Assert.InRange(r.Y + Math.Round(y * scale) + m.Anchor.Y * k * scale - 1540, -1.5, 1.5); Assert.InRange(r.X + Math.Round(x * scale) + m.Anchor.X * k * scale - (r.X + r.W * st.Foot.X), -1.5, 1.5);
        }
    }
    [Fact] public void 普通包的窗口就是整张画布_与以前一致()
    {
        using var a = new PrototypePack(); using var b = new SyntheticPack();
        foreach (var dir in new[] { a.Dir, b.Dir }) { PetPack p = PetPack.Load(dir); Assert.Null(PetImport.WhyUnusable(p)); Assert.False(p.Multi); var m = Assert.Single(p.Views).Value; foreach (var h in new[] { 90.0, 140, 280 }) { var s = new Stage([m], h); var k = h / m.BodyHeight; Assert.Equal((m.CanvasWidth * k, m.CanvasHeight * k, m.Foot), (s.Width, s.Height, s.Foot)); Assert.Equal((0, 0), s.Offset(m)); } }
    }

    // ---- 切换 ----
    [Fact] public void 四向往返_每次都是目标方向的待机_不需要重新导入()
    {
        var g = new Rig(Installed()); foreach (var v in new[] { "right", "back", "left", "front", "back", "front", "left", "right", "front" }) { Assert.True(g.V.Select(v)); Assert.Equal((v + ":idle", v), (g.At, Path.GetFileName(g.Shown.Dir))); g.Run(200); }
        Assert.All(g.Log, l => Assert.EndsWith("直接", l)); Assert.Empty(g.Missing); var n = g.P.Serial; g.V.Select("front"); Assert.Equal(n, g.P.Serial); // 选的就是现在的方向，待机不重播
    }
    [Fact] public void 画面备好之前_旧方向的画面和点击区都还在_之后一起换掉()
    {
        var g = new Rig(Installed(), "left") { Auto = false }; g.V.Select("back"); g.Run(300); Assert.Equal("left:idle", g.At); Assert.NotNull(g.P.Zones!.Paw); Assert.Equal(("back", "idle/000.png"), (g.Asked[0].Dir, g.Asked[0].File)); Assert.Single(g.Asked); // 等待期间不重复请求
        g.Asked[0].Ready(true); Assert.Equal("back:idle", g.At); Assert.Null(g.P.Zones!.Paw); Assert.Null(g.P.Zones.Mouth); var paw = g.V.Pack.Views["left"].Actions["idle"].Zones!.Paw!; Assert.NotEqual(Zone.Paw, GestureRecognizer.Hit(g.P.Zones, paw.X + paw.W / 2, paw.Y + paw.H / 2, false, false));
    }
    [Fact] public void 连续快速选择_只切到最后一个()
    {
        var g = new Rig(Installed()) { Auto = false }; foreach (var v in new[] { "right", "back", "left", "right", "left" }) g.V.Select(v); foreach (var a in g.Asked.ToList()) a.Ready(true); Assert.Equal(["left 直接"], g.Log); Assert.Equal("left:idle", g.At);
        g.V.Select("back"); g.V.Select("left"); g.Asked[^1].Ready(true); Assert.Equal("left", g.V.Current); Assert.Single(g.Log); g.V.Select("back"); g.Asked[^1].Ready(true); Assert.Equal("back", g.V.Current);
    }
    [Fact] public void 播放动作期间的选择_等播完再执行最后一次()
    {
        var g = new Rig(Installed(), "left"); Assert.True(g.Interact("paw")); g.Run(100); g.V.Select("back"); g.V.Select("front"); g.V.Select("right"); g.Run(100); Assert.Equal("left:paw", g.At); g.Run(400); Assert.Equal("right:idle", g.At); Assert.Equal(["right 直接"], g.Log); Assert.Contains("left/paw/4", g.Seen);
    }
    [Fact] public void 准备期间开始了动作_先播完再切换()
    { var g = new Rig(Installed(), "left") { Auto = false }; g.V.Select("back"); g.Interact("paw"); g.Asked[0].Ready(true); Assert.Equal("left:paw", g.At); g.Run(500); Assert.Equal(2, g.Asked.Count); g.Asked[1].Ready(true); Assert.Equal("back:idle", g.At); }
    [Fact] public void 目标画面打不开_保持当前方向并提示_之后还能切到别的方向()
    {
        var p = Installed(); var g = new Rig(p, "left"); File.Delete(Path.Combine(p.Dir, "back/idle/000.png")); g.Run(100); var n = g.P.Serial; g.V.Select("back"); Assert.Equal(["back"], g.Missing); Assert.Equal(("left", "left", n), (g.V.Current, g.V.Selected, g.P.Serial)); g.Run(5000); Assert.Single(g.Missing); Assert.True(g.V.Select("right")); Assert.Equal("right:idle", g.At);
    }

    // ---- 动作只在某些方向有 ----
    [Theory, InlineData("front"), InlineData("back"), InlineData("right")] public void 只有左侧有的动作_切过去播完再回来(string from)
    {
        var g = new Rig(Installed(), from); g.Run(200); g.Seen.Clear(); Assert.True(g.Interact("paw")); Assert.Equal("left:paw", g.At); Assert.Equal(from, g.V.Selected); g.Run(200); Assert.False(g.Interact("paw")); g.Run(400); Assert.Equal(from + ":idle", g.At);
        Assert.Equal(["left/idle/0", .. Enumerable.Range(0, 5).Select(i => $"left/paw/{i}"), "left/idle/0"], g.Seen.TakeWhile(x => x.StartsWith("left"))); Assert.Equal(["left 直接", from + " 直接"], g.Log);
    }
    [Fact] public void 借用时画面打不开_留在当前方向待机_不提示()
    { var p = Installed(); var g = new Rig(p, "back"); File.Delete(Path.Combine(p.Dir, "left/paw/000.png")); g.Run(100); g.Interact("paw"); g.Run(300); Assert.Equal("back:idle", g.At); Assert.Empty(g.Missing); }
    [Fact] public void 摸背面的头_就近切到能摸头的方向()
    { var g = new Rig(Installed(), "back"); Assert.True(g.Interact("petHead")); Assert.Contains(g.V.Current, new[] { "left", "right" }); Assert.Equal("petHead", g.P.Current); g.Run(1000); Assert.Equal("back:idle", g.At); }
    [Fact] public void 哪个方向都没有的动作_安全留在待机_不重播()
    {
        var g = new Rig(Installed(), "back"); g.Run(250); var (n, i) = (g.P.Serial, g.P.Index); foreach (var a in new[] { "stretch", "lookUp", "belly", "bellyRub", "pounce", "blink", "tail" }) Assert.False(g.Interact(a)); g.P.RevealBelly(); Assert.False(g.V.Can("pounce"));
        Assert.Equal((n, i, "back"), (g.P.Serial, g.P.Index, g.V.Current)); Assert.Empty(g.Log);
    }
    [Fact] public void 眨眼动耳朵不值得换方向()
    { var s = Copy(); Json(Path.Combine(s, "left/pet.json"), j => j["actions"]!["blink"] = j["actions"]!["paw"]!.DeepClone()); var g = new Rig(Installed(s), "back"); Assert.False(g.Interact("blink")); Assert.Equal("back", g.V.Current); Assert.True(new Rig(Installed(s), "left").Interact("blink")); }
    [Fact] public void 借用期间选了别的方向_播完去新方向()
    { var g = new Rig(Installed(), "back"); g.Interact("paw"); g.V.Select("right"); g.Run(100); Assert.Equal("left:paw", g.At); g.Run(500); Assert.Equal("right:idle", g.At); }
    [Fact] public void 侧躺全程留在同一个方向_翻回来之后才换()
    {
        var s = Copy(); Json(Path.Combine(s, "right/pet.json"), j => { var a = j["actions"]!; foreach (var (id, loop) in new[] { ("lieDown", false), ("belly", true), ("rollBack", false) }) { var x = a["petHead"]!.DeepClone(); x["loop"] = loop; a[id] = x; } });
        var g = new Rig(Installed(s), "back"); g.Reveal(); Assert.Equal("right:lieDown", g.At); g.Run(500); Assert.Equal("right:belly", g.At); g.V.Select("front"); g.Run(3000); Assert.Equal("right:belly", g.At); g.P.EndBelly(); Assert.Equal("right:rollBack", g.At); g.Run(500); Assert.Equal("front:idle", g.At);
    }
    [Fact] public void 玩球期间不换方向_结束后执行最后一次选择()
    { var g = new Rig(Installed(), "left"); g.P.Playing = true; g.P.Sustain("watch"); g.V.Select("back"); g.V.Select("right"); g.Run(3000); Assert.Equal("left", g.V.Current); g.P.Playing = false; g.V.Pump(); Assert.Equal("right:idle", g.At); }
    [Fact] public void 预览循环动作时选方向_立即生效()
    { var s = Copy(); Json(Path.Combine(s, "left/pet.json"), j => { var x = j["actions"]!["paw"]!.DeepClone(); x["loop"] = true; j["actions"]!["sleep"] = x; }); var g = new Rig(Installed(s), "back"); g.Preview("sleep"); g.Run(2000); Assert.Equal("left:sleep", g.At); g.V.Select("front"); Assert.Equal("front:idle", g.At); }
    [Fact] public void 隐藏时选方向_出来后就是新方向()
    { var g = new Rig(Installed()); g.P.SetActive(false); g.V.Select("back"); Assert.Equal("front", g.V.Current); g.P.SetActive(true); Assert.Equal("back:idle", g.At); }

    // ---- 先显示哪张图：备的图与实际开场不一致时，会闪出别的姿势 ----
    /// <summary>右侧加上侧躺一套动作，每段用不同的图，才分得清先显示的是哪一张。</summary>
    private string WithBelly(bool lieDown = true)
    {
        var s = Copy(); Json(Path.Combine(s, "right/pet.json"), j =>
        {
            var a = j["actions"]!; JsonNode Clip(bool loop, params string[] files) => new JsonObject { ["loop"] = loop, ["frames"] = new JsonArray([.. files.Select(f => (JsonNode)new JsonObject { ["file"] = f, ["ms"] = 80 })]) };
            if (lieDown) a["lieDown"] = Clip(false, "petHead/000.png", "petHead/001.png", "petHead/002.png"); a["belly"] = Clip(true, "petHead/003.png"); a["rollBack"] = Clip(false, "petHead/003.png", "petHead/001.png"); a["pounce"] = Clip(false, "petHead/002.png"); a["watch"] = Clip(true, "petHead/004.png");
        }); return s;
    }
    [Theory, InlineData("front"), InlineData("back")] public void 露肚子要换方向时_先显示侧躺的首帧_不闪出肚子(string from)
    {
        var g = new Rig(Installed(WithBelly()), from) { Auto = false }; g.Reveal(); Assert.Equal(("right", "petHead/000.png"), (g.Asked[0].Dir, g.Asked[0].File)); g.Seen.Clear(); g.Asked[0].Ready(true); Assert.Equal(("right:lieDown", "right/petHead/000.png"), (g.At, g.Screen));
        g.Run(500); Assert.Equal(["right/idle/0", "right/lieDown/0", "right/lieDown/1", "right/lieDown/2", "right/belly/0"], g.Seen.Take(5)); Assert.True(g.P.BellyUp);
    }
    [Fact] public void 减少动态或没有侧躺时_直接显示露肚子()
    {
        var g = new Rig(Installed(WithBelly()), "front", true) { Auto = false }; g.Reveal(); Assert.Equal("petHead/003.png", g.Asked[0].File); g.Asked[0].Ready(true); Assert.Equal("right:belly", g.At);
        g = new(Installed(WithBelly(false)), "front") { Auto = false }; g.Reveal(); Assert.Equal("petHead/003.png", g.Asked[0].File); g.Asked[0].Ready(true); Assert.Equal("right:belly", g.At); Assert.True(g.P.BellyUp);
    }
    [Fact] public void 设置里预览露肚子_仍直接显示这个片段()
    {
        var g = new Rig(Installed(WithBelly()), "front"); g.Preview("belly"); Assert.Equal(("right:belly", false), (g.At, g.P.BellyUp)); Assert.Equal(["right/petHead/003.png"], g.Cuts); g.Run(3000); Assert.Equal("right:belly", g.At); g.Preview("idle"); Assert.Equal("front:idle", g.At);
        g.Preview("lieDown"); Assert.Equal("right/petHead/000.png", g.Cuts[^1]); g = new(Installed(WithBelly()), "front", true); g.Preview("lieDown"); Assert.Equal("right/petHead/002.png", g.Cuts[^1]); g.Run(1200); g.Preview("paw"); Assert.Equal("left/paw/002.png", g.Cuts[^1]); // 一次性动作在减少动态时停在代表姿势
    }
    [Fact] public void 换方向去玩球_先显示盯球()
    { var g = new Rig(Installed(WithBelly()), "front") { Auto = false }; Assert.True(g.V.Borrow("pounce", m => g.P.First(m, "watch", true), () => { g.P.Playing = true; g.P.Sustain("watch"); })); g.Asked[0].Ready(true); Assert.Equal(("right:watch", "right/petHead/004.png"), (g.At, g.Screen)); }

    // ---- 准备好的图晚到、乱序、失败 ----
    [Fact] public void 过期的图晚到_不替换正在显示的画面()
    {
        var g = new Rig(Installed(), "right") { Auto = false }; g.V.Select("front"); g.V.Select("right"); g.V.Select("front"); Assert.Equal(2, g.Asked.Count); g.Asked[1].Ready(true); Assert.Equal("front:idle", g.At); g.Interact("petHead"); g.Run(170); var (at, n, screen) = (g.At, g.P.Serial, g.Screen); Assert.Equal("front/petHead/002.png", screen);
        g.Asked[0].Ready(true); Assert.Equal((at, n, screen), (g.At, g.P.Serial, g.Screen)); Assert.Single(g.Cuts); g.Asked[0].Ready(false); Assert.Empty(g.Missing); // 过期的失败也不提示
    }
    [Fact] public void 两次准备逆序完成_转身后换上的是自己那张()
    {
        using var t = new ViewPack(.25, 6, 5, null, ("front", "left")); var g = new Rig(Installed(t.Dir), "front") { Auto = false }; g.V.Select("back"); g.V.Select("left"); g.Asked[1].Ready(true); Assert.Equal("front:turns.left", g.At); g.Run(100);
        g.Asked[0].Ready(true); g.Asked[0].Ready(false); g.Run(500); Assert.Equal("left:idle", g.At); Assert.Equal(["left/idle/000.png"], g.Cuts); Assert.Empty(g.Missing); // 转身途中，另一个方向的图晚到或失败
    }
    [Fact] public void 准备期间重新导入_旧素材的图作废()
    {
        var g = new Rig(Installed(), "left") { Auto = false }; g.V.Select("back"); g.Interact("petHead"); g.V.Borrow("paw", m => g.P.First(m, "paw", false), () => Assert.Fail("旧素材的动作不该执行")); var p = PetPack.Load(g.V.Pack.Dir); PetImport.WhyUnusable(p); g.V.SetPack(p, "left"); g.Shown = g.V.Manifest; g.P.SetManifest(g.Shown);
        g.Asked[0].Ready(true); g.Asked[0].Ready(false); Assert.Equal("left:idle", g.At); Assert.Empty(g.Cuts); Assert.Empty(g.Missing); g.V.Select("back"); g.Asked[^1].Ready(true); Assert.Equal("back:idle", g.At);
    }
    [Fact] public void 准备期间开关减少动态_重新准备要先显示的那张()
    {
        var g = new Rig(Installed(WithBelly()), "front") { Auto = false }; g.Reveal(); g.P.SetMood(false, true, false); g.Asked[0].Ready(true); Assert.Equal("front:idle", g.At); Assert.Equal("petHead/003.png", g.Asked[1].File); g.Asked[1].Ready(true); Assert.Equal(["right/petHead/003.png"], g.Cuts); Assert.Equal("right:belly", g.At);
    }
    [Fact] public void 眨眼时也能借用别的方向_准备期间开始眨眼也不吞掉()
    {
        var s = WithBelly(); Json(Path.Combine(s, "front/pet.json"), j => j["actions"]!["blink"] = j["actions"]!["petHead"]!.DeepClone()); var p = Installed(s);
        var g = new Rig(p, "front") { Auto = false }; g.P.Interact("blink"); g.Run(100); Assert.Equal("front:blink", g.At); g.Reveal(); g.Asked[0].Ready(true); Assert.Equal("right:lieDown", g.At); // 与右侧自己眨眼时双击的反应一致
        g = new(p, "front") { Auto = false }; g.Reveal(); g.P.Interact("blink"); g.Asked[0].Ready(true); Assert.Equal("right:lieDown", g.At);
        g = new(p, "front") { Auto = false }; g.P.Interact("blink"); g.V.Select("back"); Assert.Empty(g.Asked); g.Run(500); g.Asked[0].Ready(true); Assert.Equal("back:idle", g.At); // 只换方向不着急，等眨完
        g = new(p, "front") { Auto = false }; g.Reveal(); g.P.Interact("petHead"); g.Asked[0].Ready(true); g.Run(5000); Assert.Equal("front:idle", g.At); Assert.Empty(g.Cuts); // 准备期间开始了别的动作，过后不补做
    }

    // ---- 减少动态、信封 ----
    [Fact] public void 减少动态_直接换到目标方向的静止画面()
    {
        var g = new Rig(Installed(), "back", true); g.V.Select("front"); g.Run(60_000); Assert.Equal("front:idle", g.At); Assert.Null(g.P.NextDue); g.V.Select("back"); Assert.True(g.Interact("paw")); Assert.Equal(("left:paw", 2), (g.At, g.P.Index)); g.Run(1200); Assert.Equal("back:idle", g.At); Assert.Null(g.P.NextDue);
    }
    [Fact] public void 叼信时转到背面_没有信封位置_转回来又有()
    { var g = new Rig(Installed(), "left"); g.P.SetMood(false, false, true); Assert.NotNull(g.P.Zones!.Mouth); g.V.Select("back"); Assert.Null(g.P.Zones!.Mouth); g.V.Select("right"); Assert.Equal(g.V.Pack.Views["right"].Actions["idle"].Zones!.Mouth!.X, g.P.Zones!.Mouth!.X); }

    // ---- 真实转身动画的接口 ----
    [Fact] public void 有转身动画就播完再换_没有才直接切换()
    {
        using var t = new ViewPack(.25, 6, 5, null, ("front", "left"), ("left", "front")); var g = new Rig(Installed(t.Dir)); g.V.Select("left"); Assert.Equal("front:turns.left", g.At); Assert.Null(g.P.Zones); Assert.False(g.Interact("petHead")); g.Run(480); Assert.Equal("front:turns.left", g.At); g.Run(40); Assert.Equal("left:idle", g.At);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"front/turns.left/{i}"), g.Seen.Where(x => x.Contains("turns"))); g.V.Select("back"); Assert.Equal("back:idle", g.At); g.V.Select("front"); Assert.Equal("front:idle", g.At); Assert.Equal(["left 转身", "back 直接", "front 直接"], g.Log);
    }
    [Fact] public void 转身途中改选或被打断_最后仍到选定的方向()
    {
        using var t = new ViewPack(.25, 6, 5, null, ("front", "left"), ("left", "front")); var g = new Rig(Installed(t.Dir)); g.V.Select("left"); g.Run(100); g.V.Select("right"); g.Run(450); Assert.Equal("right:idle", g.At); Assert.Equal(["left 转身", "right 直接"], g.Log);
        g.V.Select("front"); g.V.Select("left"); g.Run(100); Assert.True(g.P.Interact("petHead", false)); g.Run(2000); Assert.Equal("left:idle", g.At); // 提醒打断转身，动作播完后重新转
        g = new(Installed(t.Dir), "front", true); g.V.Select("left"); Assert.Equal(["left 直接"], g.Log); // 减少动态不播转身
    }
    [Fact] public void 转身素材缺太多_停用并改为直接切换()
    {
        using var t = new ViewPack(.25, 6, 5, null, ("front", "left")); foreach (var i in new[] { 2, 3, 4, 5 }) File.Delete(Path.Combine(t.Dir, $"front/turn-left/{i:000}.png")); Json(Path.Combine(t.Dir, "back/pet.json"), j => j["turns"]!["front"] = JsonNode.Parse("""{"frames":[{"file":"idle/000.png"}]}"""));
        var r = PetImport.Import(t.Dir, Pets, When); Assert.NotNull(r.Id); Assert.Contains(r.Warnings, w => w.Contains("turns.left") && w.Contains("直接切换")); Assert.Contains(r.Warnings, w => w.Contains("turns.front") && w.Contains("相邻")); var g = new Rig(PetPack.Load(Path.Combine(Pets, r.Id!))); PetImport.WhyUnusable(g.V.Pack); g.V.Select("left"); Assert.Equal("left:idle", g.At);
    }
    [Fact] public void 方向的相邻关系()
    { Assert.Equal((1, 1, 2, 2, 0, null), (PetPack.Steps("front", "left"), PetPack.Steps("left", "front"), PetPack.Steps("front", "back"), PetPack.Steps("left", "right"), PetPack.Steps("back", "back"), PetPack.Steps("", "left"))); }
}

public class DemoPack
{
    /// <summary>导出一份可以在设置里导入的示例包：把环境变量 KITTY_VIEW_DEMO 设为要写入的新文件夹。带起身、站着转身、走路和趴下，会自己活动。</summary>
    [LocalPackFact("KITTY_VIEW_DEMO")] public void 导出多视角示例包()
    { using var _ = new ViewPack(true, .75, 20, 8, Environment.GetEnvironmentVariable("KITTY_VIEW_DEMO"), []); }
}
