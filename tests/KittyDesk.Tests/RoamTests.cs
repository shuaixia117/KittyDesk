using System.Text.Json.Nodes;
namespace KittyDesk.Tests;

/// <summary>她自己活动：路线、节奏、打断。素材是几何体，见 <see cref="RoamPack"/>。</summary>
public class RoamTests(RoamPack pack) : TempDir, IClassFixture<RoamPack>
{
    private int _n;
    private PetPack Pack(Action<string, JsonNode>? edit = null)
    {
        var to = Path.Combine(Dir, "p" + ++_n); foreach (var f in Directory.GetFiles(pack.Dir, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(pack.Dir, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t); }
        if (edit is not null) foreach (var v in PetPack.Directions) { var f = Path.Combine(to, v, "pet.json"); var j = JsonNode.Parse(File.ReadAllText(f))!; edit(v, j); File.WriteAllText(f, j.ToJsonString()); }
        var p = PetPack.Load(to); Assert.Null(PetImport.WhyUnusable(p)); return p;
    }
    private static string Text(IEnumerable<RoamStep>? r) => r is null ? "没有" : string.Join(" ", r.Select(s => $"{s.View}:{s.Clip}{(s.Loops > 1 ? "×" + s.Loops : "")}"));

    private sealed class Rig
    {
        public double Now; public readonly PetPlayer P; public readonly ViewSwitcher<string> V; public readonly List<(string View, string Clip, int Index, double At)> Seen = []; public int Done; public bool Auto = true; public readonly List<Action<string?>> Asked = []; private PetManifest _m;
        public Rig(PetPack p, string view)
        {
            _m = p.Views[view]; P = new(_m, () => Now, new(3)); V = new(P, (_, f, ready) => { if (Auto) ready(f); else Asked.Add(x => ready(x is null ? null : f)); }, (m, f, start) => { _m = m; start(); Assert.Equal(P.Action.Frames[P.Index].File, f); });
            V.SetPack(p, view); P.SetManifest(_m); P.Changed += V.Pump; P.FrameShown += (a, i) => Seen.Add((Path.GetFileName(_m.Dir), a, i, Now)); V.Traveled += () => Done++; P.SetActive(true); Seen.Clear();
        }
        public void Run(double ms) { var end = Now + ms; while (P.NextDue is { } d && d <= end) { Now = Math.Max(Now, d); P.Tick(); } Now = end; }
        public string At => $"{V.Current}:{P.Current}";
        public string Clips { get { var l = new List<string>(); foreach (var s in Seen) if (l.Count == 0 || l[^1] != $"{s.View}:{s.Clip}") l.Add($"{s.View}:{s.Clip}"); return string.Join(" ", l); } }
    }

    // ---- 路线 ----
    [Theory]
    [InlineData("front", "left", "front:rise front:turns.left left:settle")]
    [InlineData("left", "right", "left:rise left:turns.front front:turns.right right:settle")]
    [InlineData("front", "front", "")]
    public void 转身的路线_先起身再转再趴下_不跳过相邻方向(string from, string to, string expect) => Assert.Equal(expect, Text(Roam.Route(Pack(), from, to)));
    [Theory]
    [InlineData("front", "front", "left", 3, "front:rise front:turns.left left:walk×3 left:turns.front front:settle")]
    [InlineData("right", "right", "right", 2, "right:rise right:walk×2 right:settle")]
    [InlineData("back", "front", "right", 1, "back:rise back:turns.right right:walk right:turns.front front:settle")]
    public void 走路的路线_先转到要走的那一侧(string from, string to, string side, int loops, string expect) => Assert.Equal(expect, Text(Roam.Route(Pack(), from, to, (side, loops))));

    [Fact] public void 接不上就不去_不用直接换图冒充()
    {
        var noRise = Pack((_, j) => j["actions"]!.AsObject().Remove("rise")); Assert.Null(Roam.Route(noRise, "front", "left")); Assert.Null(Roam.Route(noRise, "left", "left", ("left", 1))); Assert.False(Roam.Possible(noRise)); Assert.Null(new Roam(new(1)).Next(noRise, "front", 9999, 9999));
        var noSettle = Pack((v, j) => { if (v == "left") j["actions"]!.AsObject().Remove("settle"); }); Assert.Null(Roam.Route(noSettle, "left", "left", ("left", 1))); Assert.NotNull(Roam.Route(noSettle, "front", "right")); // 只有左侧趴不下
        var noTurn = Pack((_, j) => j.AsObject().Remove("turns")); Assert.Null(Roam.Route(noTurn, "front", "left")); Assert.Null(Roam.Route(noTurn, "front", "front", ("left", 1))); Assert.Equal("left:rise left:walk left:settle", Text(Roam.Route(noTurn, "left", "left", ("left", 1))));
        var noStride = Pack((v, j) => { if (v is "left" or "right") j["actions"]!["walk"]!.AsObject().Remove("stride"); }); Assert.Null(Roam.Route(noStride, "left", "left", ("left", 1))); Assert.Contains(noStride.Validate().Warnings, w => w.Contains("walk") && w.Contains("stride")); Assert.True(Roam.Possible(noStride)); // 仍能转身
        Assert.Null(Roam.Route(Pack(), "front", "front", ("front", 1))); Assert.False(Roam.Possible(PetManifest.Load(Path.Combine(pack.Dir, "left"))));
    }
    [Fact] public void 趴着转身的旧素材_不用起身()
    { using var t = new ViewPack(.25, 6, 5, null, ("front", "left"), ("left", "front")); var p = PetPack.Load(t.Dir); PetImport.WhyUnusable(p); Assert.Equal("front:turns.left", Text(Roam.Route(p, "front", "left"))); Assert.Null(Roam.Route(p, "front", "back")); Assert.True(Roam.Possible(p)); }
    [Fact] public void 新动作可有可无_不提醒缺少_也不算不认识()
    { Assert.DoesNotContain(Pack().Validate().Warnings, w => w.Contains("rise") || w.Contains("walk") || w.Contains("settle")); using var t = new SmallViewPack(); Assert.DoesNotContain(PetPack.Load(t.Dir).Validate().Warnings, w => w.Contains("rise") || w.Contains("walk")); }

    [Fact] public void 文档里的写法读得懂()
    {
        var doc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "pet-assets.md")).ReplaceLineEndings("\n"); doc = doc[doc.IndexOf("### 自己走动")..]; var at = doc.IndexOf("```json\n") + 8; var j = JsonNode.Parse(doc[at..doc.IndexOf("\n```", at)])!;
        var p = Pack((v, m) => { if (v != "left") return; foreach (var k in new[] { "rise", "walk", "settle" }) { var c = j["actions"]![k]!.DeepClone(); foreach (var f in c["frames"]!.AsArray()) f!["file"] = "idle/000.png"; m["actions"]![k] = c; } var t = j["turns"]!["front"]!.DeepClone(); t["frames"]![0]!["file"] = "idle/000.png"; m["turns"]!["front"] = t; });
        Assert.Equal(140, p.Views["left"].Actions["walk"].Stride); Assert.Equal("left:rise left:walk×2 left:turns.front front:settle", Text(Roam.Route(p, "left", "front", ("left", 2))));
    }

    // ---- 决定 ----
    [Fact] public void 随机五千次_不走出范围_方向都去得到_多半面向人()
    {
        var p = Pack(); var r = new Roam(new(7)); var stride = p.Views["left"].Actions["walk"].Stride; double x = 700; const double room = 1500; var at = "front"; var ends = new Dictionary<string, int>(); int walks = 0, none = 0; var seen = new List<double>();
        for (var i = 0; i < 5000; i++)
        {
            if (r.Next(p, at, x, room - x) is not { } way) { none++; continue; } Assert.Equal(at, way[0].View); var pose = false; var v = at;
            foreach (var s in way) { Assert.Equal(v, s.View); if (s.Clip == "rise") { Assert.False(pose); pose = true; } else if (s.Clip == "settle") { Assert.True(pose); pose = false; } else if (s.Clip == "walk") { Assert.True(pose); walks++; x += (s.View == "right" ? 1 : -1) * s.Loops * stride; Assert.InRange(x, -1e-6, room + 1e-6); } else { Assert.True(pose); v = s.Clip[6..]; } }
            Assert.False(pose); at = v; ends[v] = ends.GetValueOrDefault(v) + 1; seen.Add(x);
        }
        Assert.Equal(0, none); Assert.InRange(walks, 3000, 5000); Assert.Equal(4, ends.Count); Assert.True(ends["front"] > ends["back"] * 2, string.Join(",", ends)); Assert.True(seen.Min() < room * .15 && seen.Max() > room * .85); // 到处都去，不总待在一处
    }
    [Fact] public void 两边都没有地方_只转身不走()
    { var p = Pack(); var r = new Roam(new(2)); for (var i = 0; i < 300; i++) Assert.DoesNotContain(r.Next(p, "front", 5, 5)!, s => s.Clip == "walk"); }
    [Fact] public void 隔一阵才动_刚被碰过再等等()
    { var r = new Roam(new(5)); Assert.Equal(double.MaxValue, r.Due); for (var i = 0; i < 200; i++) { r.Rest(1000); Assert.InRange(r.Due, 41_000, 131_000); } var d = r.Due; r.Disturb(1000); Assert.Equal(d, r.Due); r.Disturb(d); Assert.Equal(d + 25_000, r.Due); }

    // ---- 播放 ----
    [Fact] public void 整段连着播_每帧都在_走几轮就播几轮_最后停在新方向()
    {
        var p = Pack(); var g = new Rig(p, "front"); g.Run(500); g.Seen.Clear(); var way = Roam.Route(p, "front", "front", ("left", 3))!; var t0 = g.Now; Assert.True(g.V.Travel(way)); Assert.True(g.V.Traveling); Assert.False(g.P.AtRest);
        var total = way.Sum(s => (s.Clip.StartsWith("turns.") ? p.Views[s.View].Turns[s.Clip[6..]] : p.Views[s.View].Actions[s.Clip]).Frames.Sum(f => f.Ms) * s.Loops); g.Run(total + 1); Assert.Equal("front:idle", g.At); Assert.Equal(1, g.Done); Assert.False(g.V.Traveling); Assert.Equal("front", g.V.Selected);
        Assert.Equal(total, g.Seen.Last(s => s.Clip == "settle").At + 50 - t0, 3); var walk = g.Seen.Where(s => s.Clip == "walk").Select(s => s.Index).ToList(); var n = p.Views["left"].Actions["walk"].Frames.Count; Assert.Equal(Enumerable.Range(0, 3 * n).Select(i => i % n), walk);
        foreach (var s in way.Where(s => s.Clip != "walk")) Assert.Contains(g.Seen, x => x.View == s.View && x.Clip == s.Clip && x.Index == (s.Clip.StartsWith("turns.") ? p.Views[s.View].Turns[s.Clip[6..]] : p.Views[s.View].Actions[s.Clip]).Frames.Count - 1);
        g.V.Travel(Roam.Route(p, "front", "right")!); g.Run(9000); Assert.Equal(("right:idle", "right"), (g.At, g.V.Selected)); g.Run(60_000); Assert.Equal("right:idle", g.At);
    }
    [Fact] public void 途中点她_就地趴下_不做触摸反应()
    {
        var p = Pack(); var g = new Rig(p, "left"); g.V.Travel(Roam.Route(p, "left", "front", ("left", 5))!); g.Run(p.Views["left"].Actions["rise"].Frames.Sum(f => f.Ms) + 700); Assert.Equal("left:walk", g.At); Assert.Null(g.P.Zones); Assert.False(g.P.Interact("petHead")); g.P.RevealBelly(); Assert.False(g.P.BellyUp);
        g.V.Halt(); Assert.Equal("left:settle", g.At); g.V.Halt(); g.Run(5000); Assert.Equal("left:idle", g.At); Assert.Equal(1, g.Done); Assert.Equal("left", g.V.Selected); Assert.True(g.P.Interact("petHead"));
    }
    [Fact] public void 转到一半点她_转完再趴下()
    { var p = Pack(); var g = new Rig(p, "front"); g.V.Travel(Roam.Route(p, "front", "front", ("right", 4))!); g.Run(p.Views["front"].Actions["rise"].Frames.Sum(f => f.Ms) + 100); Assert.Equal("front:turns.right", g.At); g.V.Halt(); Assert.Equal("front:turns.right", g.At); g.Run(6000); Assert.Equal("right:idle", g.At); Assert.Equal("front:rise front:turns.right right:idle right:settle right:idle", g.Clips); }
    [Fact] public void 提醒打断_马上回到趴着_不再继续走()
    { var p = Pack(); var g = new Rig(p, "front"); g.V.Travel(Roam.Route(p, "front", "back", ("left", 4))!); g.Run(900); g.V.Abort(); Assert.Equal("idle", g.P.Current); Assert.Equal(1, g.Done); Assert.True(g.P.Interact("petHead", false)); g.Run(20_000); Assert.Equal("idle", g.P.Current); Assert.DoesNotContain(g.Seen, s => s.At > 900 && s.Clip is not ("idle" or "petHead")); Assert.Equal(1, g.Done); }
    [Fact] public void 转身后等画面时被打断_晚到的图不再换方向()
    {
        var p = Pack(); var g = new Rig(p, "front") { Auto = false }; g.V.Travel(Roam.Route(p, "front", "left")!); g.Run(5000); Assert.Equal("front:turns.left", g.At); Assert.Single(g.Asked); g.V.Abort(); g.Asked[0]("x"); Assert.Equal("front:idle", g.At);
        g.V.Travel(Roam.Route(p, "front", "left")!); g.Run(5000); g.Asked[1](null); Assert.Equal("front:idle", g.At); Assert.Equal("front", g.V.Selected); // 打不开：留在原方向
        g.V.Travel(Roam.Route(p, "front", "left")!); g.P.SetActive(false); g.P.SetActive(true); g.Run(5000); Assert.Equal("front:idle", g.At); Assert.False(g.V.Traveling); // 隐藏后再出现
    }
    [Fact] public void 被别的动作直接打断_也算结束_之后还能再走()
    {
        var p = Pack(); var g = new Rig(p, "left"); g.V.Travel(Roam.Route(p, "left", "front", ("left", 4))!); g.Run(900); Assert.True(g.P.Interact("petHead", false)); Assert.Equal((1, false), (g.Done, g.V.Traveling)); g.Run(5000); Assert.Equal("left:idle", g.At); Assert.Equal(1, g.Done);
        g.Auto = false; Assert.True(g.V.Travel(Roam.Route(p, "left", "front")!)); g.Run(5000); g.P.Interact("petHead", false); g.Asked[^1]("x"); Assert.Equal("left:petHead", g.At); Assert.Equal(2, g.Done); // 等新方向的图时被打断，图晚到也不换
    }
    [Fact] public void 走几轮之间不停顿_非相邻方向的转身不用()
    {
        var p = Pack((v, j) => { if (v == "left") { j["actions"]!["walk"]!["loop"] = false; j["actions"]!["walk"]!["restMs"] = new JsonArray(3000, 4000); } if (v == "front") j["turns"]!["back"] = j["turns"]!["left"]!.DeepClone(); });
        Assert.Equal(4, Roam.Route(p, "front", "back")!.Count); var g = new Rig(p, "left"); g.V.Travel(Roam.Route(p, "left", "left", ("left", 3))!); g.Run(8000); var t = g.Seen.Where(s => s.Clip == "walk").Select(s => s.At).ToList(); Assert.All(t.Zip(t.Skip(1)), x => Assert.InRange(x.Second - x.First, 1, 61));
    }
    [Fact] public void 连着转两次_中间那张相同的站姿只显示一次()
    {
        string File0(PetPack q, string v, string to, Index i) => Path.Combine(q.Views[v].Dir, q.Views[v].Turns[to].Frames[i].File);
        var p = Pack(); File.Copy(File0(p, "front", "left", 1), File0(p, "front", "left", 0), true); Assert.False(p.Repeats("right", "front", "left")); Assert.True(p.Repeats("left", "front", "right")); Assert.False(p.Repeats("back", "front", "left"));
        var g = new Rig(p, "right"); g.V.Travel(Roam.Route(p, "right", "left")!); g.Run(20_000); Assert.Equal(0, g.Seen.First(s => s.Clip == "turns.left").Index); // 不是同一张，两张都要
        p = Pack(); Assert.True(p.Repeats("right", "front", "left")); g = new(p, "right"); g.V.Travel(Roam.Route(p, "right", "left")!); g.Run(20_000); Assert.Equal("left:idle", g.At); var n = p.Views["front"].Turns["left"].Frames.Count; Assert.Equal(Enumerable.Range(1, n - 1), g.Seen.Where(s => s.Clip == "turns.left").Select(s => s.Index));
        g = new(p, "front"); g.V.Travel(Roam.Route(p, "front", "left")!); g.Run(20_000); Assert.Equal(0, g.Seen.First(s => s.Clip == "turns.left").Index); // 起身之后的转身从头播
    }
    [Fact] public void 掉头可以从正面也可以从背面_随机时两边都有()
    {
        var p = Pack(); Assert.Equal("left:rise left:turns.back back:turns.right right:settle", Text(Roam.Route(p, "left", "right", "back"))); Assert.Equal("front:rise front:turns.left left:settle", Text(Roam.Route(p, "front", "left", "back"))); // 近的一侧不绕路
        var r = new Roam(new(6)); int front = 0, back = 0; for (var i = 0; i < 2000; i++) foreach (var s in r.Next(p, i % 2 == 0 ? "left" : "right", 900, 900)!.Zip(r.Next(p, "left", 900, 900)!)) { if (s.First.Clip == "turns.front") front++; if (s.First.Clip == "turns.back") back++; } Assert.True(front > back && back > front / 6, $"{front} {back}");
    }

    [Fact] public void 出发前要准备时_照常趴着_叫停就不去了_备好了再起身()
    {
        var p = Pack(); var g = new Rig(p, "front"); var way = Roam.Route(p, "front", "front", ("left", 2))!; Action? go = null; Assert.True(g.V.Travel(way, x => go = x)); Assert.True(g.V.Traveling); g.Run(300); Assert.Equal("front:idle", g.At); Assert.Equal("rise turns.left walk", string.Join(" ", g.V.Ahead.Take(3).Select(a => p.Views["front"].Actions["rise"] == a.Clip ? "rise" : p.Views["front"].Turns["left"] == a.Clip ? "turns.left" : p.Views["left"].Actions["walk"] == a.Clip && a.View == p.Views["left"] ? "walk" : "?")));
        g.V.Halt(); Assert.Equal((1, false), (g.Done, g.V.Traveling)); go!(); g.Run(5000); Assert.Equal("front:idle", g.At); Assert.Equal(1, g.Done); Assert.Empty(g.V.Ahead);
        g.V.Travel(way, x => go = x); go!(); Assert.Equal("front:rise", g.At); go!(); Assert.Equal("front:rise", g.At); g.Run(60_000); Assert.Equal(("front:idle", 2), (g.At, g.Done)); Assert.Contains(g.Seen, s => s.Clip == "walk"); // 晚到的第二次调用不算
        g.V.Travel(way, x => go = x); Assert.True(g.P.Interact("petHead")); Assert.True(g.V.Traveling); go!(); Assert.Equal(("front:petHead", 3, false), (g.At, g.Done, g.V.Traveling)); g.Run(3000); // 准备时在忙别的，这趟就算了
        g.V.Travel(way, x => go = x); g.V.Abort(); go!(); Assert.Equal(("front:idle", 4), (g.At, g.Done)); g.V.Travel(way, x => go = x); g.V.SetPack(p, "back"); g.P.SetManifest(p.Views["back"]); go!(); Assert.False(g.V.Traveling);
    }
    [Fact] public void 要做的动作只有别的方向有_起身转过去趴下再做_不直接换图()
    {
        var p = Pack((v, j) => { if (v != "left") j["actions"]!.AsObject().Remove("petHead"); }); var did = 0; bool Pet(Rig g) => g.V.Borrow("petHead", m => g.P.First(m, "petHead", false), () => { did++; g.P.Interact("petHead", false); }); var g = new Rig(p, "front"); var cut = 0; g.V.Switched += (_, turned) => { if (!turned) cut++; };
        Assert.True(Pet(g)); Assert.Equal("front:rise", g.At); g.Run(20_000); Assert.Equal("front:rise front:turns.left left:idle left:settle left:idle left:petHead left:idle", g.Clips); Assert.Equal((0, "left", 1), (cut, g.V.Selected, g.Done)); Assert.False(Pet(g)); Assert.Equal(1, did); // 到了就留在那边，这一侧本来就会
        g = new(p, "front"); Pet(g); g.Run(200); g.V.Halt(); g.Run(20_000); Assert.Equal("front:rise front:settle front:idle", g.Clips); // 途中点她：停下，不再做
        g = new(p, "front"); Pet(g); g.Run(200); g.V.Abort(); g.Run(20_000); Assert.Equal("front:idle", g.At); Assert.DoesNotContain(g.Seen, s => s.Clip == "petHead"); g.V.Travel(Roam.Route(p, "front", "right")!); g.Run(20_000); Assert.Equal(1, did); // 上次没做成的，不会留到下一趟
        g = new(p, "front"); g.P.SetMood(false, true, false); Assert.True(Pet(g)); Assert.Equal("left:petHead", g.At); // 减少动态：不走动，直接换
        var stuck = Pack((v, j) => { if (v != "left") j["actions"]!.AsObject().Remove("petHead"); j["actions"]!.AsObject().Remove("rise"); }); g = new(stuck, "front"); Assert.True(Pet(g)); Assert.Equal("left:petHead", g.At); g.Run(5000); Assert.Equal("front:idle", g.At); // 起不了身的素材照旧
    }
    [Fact] public void 这一面没有睡觉的动作_转到有的一面再睡()
    {
        var p = Pack((v, j) => { if (v != "back") j["actions"]!["sleep"] = j["actions"]!["idle"]!.DeepClone(); }); var g = new Rig(p, "back"); Assert.True(g.V.Reaches("sleep")); g.P.SetMood(true, false, false); Assert.True(g.V.Seek("sleep")); Assert.False(g.V.Seek("sleep")); g.Run(20_000);
        Assert.Equal("back:rise back:turns.right right:sleep right:settle right:sleep", g.Clips); Assert.Equal(("right:sleep", 1), (g.At, g.Done)); // 换清单时内部先记一次静息姿态，当场就接上卧下 Assert.False(g.V.Seek("sleep")); Assert.Equal("right:sleep", g.At); Assert.True(g.V.Reaches("sleep"));
        var stuck = Pack((v, j) => { var a = j["actions"]!.AsObject(); if (v != "back") a["sleep"] = a["idle"]!.DeepClone(); a.Remove("rise"); }); g = new(stuck, "back"); Assert.False(g.V.Reaches("sleep")); g.P.SetMood(true, false, false); Assert.False(g.V.Seek("sleep")); g.Run(3000); Assert.Equal("back:idle", g.At); // 起不了身就照旧趴着，不直接换图
    }
    [Fact] public void 途中选方向_不走了_直接去选的方向()
    { var p = Pack(); var g = new Rig(p, "front"); g.V.Travel(Roam.Route(p, "front", "front", ("left", 4))!); g.Run(900); Assert.True(g.V.Select("back")); Assert.Equal("back:idle", g.At); g.Run(9000); Assert.Equal("back:idle", g.At); }
    [Fact] public void 忙着的时候不出发()
    {
        var p = Pack(); var g = new Rig(p, "left"); g.P.Interact("petHead"); Assert.False(g.V.Travel(Roam.Route(p, "left", "front")!)); g.Run(3000); Assert.False(g.V.Travel(Roam.Route(p, "right", "front")!)); Assert.False(g.V.Travel([])); g.P.SetMood(false, true, false); Assert.False(g.V.Travel(Roam.Route(p, "left", "front")!)); // 起点不对、没有路线、减少动态
        g.V.Select("front"); Assert.Equal("front:idle", g.At); // 站着的转身不会从趴姿直接播
    }

    /// <summary>画面里着地的脚，加上窗口的位移后应当停在原地。</summary>
    [Theory, InlineData("left"), InlineData("right")] public void 步幅与画面里的脚对得上_不打滑(string side)
    {
        var m = Pack().Views[side]; var a = m.Actions["walk"]; double total = a.Frames.Sum(f => f.Ms), t = 0; var dir = side == "right" ? 1 : -1; var foot = new List<double>();
        // 近侧前腿着地的那几帧：左边是一轮的开头，右边是中段
        for (var i = 0; i < a.Frames.Count; i++) { if (side == "left" ? t / total < .25 : t / total is >= .25 and < .75) foot.Add(Toe(Path.Combine(m.Dir, a.Frames[i].File), m, side) + dir * a.Stride * t / total); t += a.Frames[i].Ms; }
        Assert.True(foot.Count >= 3); Assert.InRange(foot.Max() - foot.Min(), 0, 1.6); // 画布缩到四分之一，一个像素的取整误差属正常
    }
    /// <summary>近侧前腿最下面一行的前缘。</summary>
    private static double Toe(string file, PetManifest m, string side)
    { var (w, h, px) = PrototypePack.ReadRgba(file); var y = (int)m.Anchor.Y - 1; var xs = Enumerable.Range(0, w).Where(x => px[((y - 1) * w + x) * 4 + 3] > 128).ToList(); return side == "left" ? xs.Min() : xs.Max(); }
}
