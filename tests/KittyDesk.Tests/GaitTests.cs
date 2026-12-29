using System.Text.Json.Nodes;
namespace KittyDesk.Tests;

/// <summary>带起步、收步和逐帧位移的走路。动作由几何体测试包的图拼成，只核对时序、位移和接法。</summary>
public class GaitTests(RoamPack pack) : TempDir, IClassFixture<RoamPack>
{
    // 起步逐帧加速，走路 9 帧一轮，收步先保持原速再减到零。
    private static readonly double[] StartPx = [0, 1.25, 3.5, 6.705], WalkPx = [.. Enumerable.Repeat(6.705, 9)], StopPx = [6.705, 6.705, 6.705, 6.705, 6.705, 5.1, 2.2, .4, 0, 0];
    /// <summary>收步前五帧与走路前五帧同相位，之后接不上，等走完一轮。</summary>
    private static readonly int?[] WalkToStop = [1, 2, 3, 4, 5, null, null, null, 0], StartToStop = [null, null, null, 0];
    private int _n;

    private PetPack Pack(Action<string, JsonNode>? edit = null, Action<string>? files = null)
    {
        var to = Path.Combine(Dir, "p" + ++_n); foreach (var f in Directory.GetFiles(pack.Dir, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(pack.Dir, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t); }
        foreach (var v in PetPack.Directions)
        {
            var file = Path.Combine(to, v, "pet.json"); var j = JsonNode.Parse(File.ReadAllText(file))!; var a = j["actions"]!;
            if (v is "left" or "right")
            {
                JsonNode Clip(string id, double[] px) { var l = new JsonArray(); for (var i = 0; i < px.Length; i++) { var f = $"{id}/{i:000}.png"; if (id != "walk") { Directory.CreateDirectory(Path.Combine(to, v, id)); File.Copy(Path.Combine(to, v, "walk/000.png"), Path.Combine(to, v, f)); } l.Add(new JsonObject { ["file"] = f, ["ms"] = i % 2 == 0 ? 62 : 63, ["forward"] = px[i] }); } return new JsonObject { ["frames"] = l }; }
                a["start"] = Clip("start", StartPx); a["walk"] = Clip("walk", WalkPx); a["walk"]!["loop"] = true; a["stop"] = Clip("stop", StopPx);
                a["stop"]!["enter"] = new JsonObject { ["walk"] = new JsonArray([.. WalkToStop.Select(x => (JsonNode?)x)]), ["start"] = new JsonArray([.. StartToStop.Select(x => (JsonNode?)x)]) };
            }
            else { a.AsObject().Remove("rise"); a.AsObject().Remove("settle"); } // 与现有真实素材一样，正面和背面只能路过
            edit?.Invoke(v, j); File.WriteAllText(file, j.ToJsonString());
        }
        files?.Invoke(to); var p = PetPack.Load(to); Assert.Null(PetImport.WhyUnusable(p)); return p;
    }
    private static string Text(IEnumerable<RoamStep>? r) => r is null ? "没有" : string.Join(" ", r.Select(s => $"{s.View}:{s.Clip}{(s.Loops > 1 ? "×" + s.Loops : "")}"));

    private sealed class Rig
    {
        public double Now, X; public readonly PetPlayer P; public readonly ViewSwitcher<string> V; public readonly List<(string View, string Clip, int Index, double At, double X, bool Joined)> Seen = []; public int Done; private PetManifest _m;
        public Rig(PetPack p, string view)
        {
            _m = p.Views[view]; P = new(_m, () => Now, new(3)); V = new(P, (_, f, ready) => ready(f), (m, f, start) => { _m = m; start(); Assert.Equal(P.Action.Frames[P.Index].File, f); });
            V.SetPack(p, view); P.SetManifest(_m); P.Changed += V.Pump; P.FrameShown += (a, i) => { X += (_m.Facing == "right" ? 1 : -1) * P.Forward; Seen.Add((Path.GetFileName(_m.Dir), a, i, Now, X, P.Joined)); }; V.Traveled += () => Done++; P.SetActive(true); Seen.Clear(); X = 0;
        }
        public void Run(double ms, double late = 0) { var end = Now + ms; while (P.NextDue is { } d && d <= end) { Now = Math.Max(Now, d + late); P.Tick(); } Now = Math.Max(Now, end); }
        public void Until(string clip, int index) { for (var i = 0; i < 5000 && !(P.Current == clip && P.Index == index); i++) { Now = Math.Max(Now, P.NextDue!.Value); P.Tick(); } Assert.Equal((clip, index), (P.Current, P.Index)); }
        public string At => $"{V.Current}:{P.Current}";
        public string Clips { get { var l = new List<string>(); foreach (var s in Seen) if (l.Count == 0 || l[^1] != $"{s.View}:{s.Clip}") l.Add($"{s.View}:{s.Clip}"); return string.Join(" ", l); } }
    }

    // ---- 路线 ----
    [Fact] public void 走路总是起步_循环_收步()
    {
        var p = Pack(); Assert.Equal("right:rise right:start right:walk×3 right:stop right:settle", Text(Roam.Route(p, "right", "right", ("right", 3)))); Assert.Equal("left:rise left:start left:stop left:settle", Text(Roam.Route(p, "left", "left", ("left", 0))));
        Assert.Equal("right:rise right:start right:walk×2 right:stop right:turns.front front:turns.left left:start left:walk left:stop left:settle", Text(Roam.Route(p, "right", "left", ("right", 2), ("left", 1))));
        Assert.Null(Roam.Route(p, "right", "front")); Assert.Null(Roam.Route(p, "front", "left")); Assert.True(Roam.Possible(p)); // 正面、背面没有起卧：不去那里趴，也不从那里出发
        Assert.DoesNotContain(p.Validate().Warnings, w => w.StartsWith("start") || w.StartsWith("stop") || w.Contains("rise"));
    }
    [Fact] public void 起步或收步坏了_不走路_不从站姿直接跳进循环()
    {
        foreach (var clip in new[] { "start", "stop" })
        {
            var p = Pack(files: d => { foreach (var v in new[] { "left", "right" }) Directory.Delete(Path.Combine(d, v, clip), true); }); Assert.Null(Roam.Route(p, "left", "left", ("left", 2))); Assert.NotNull(Roam.Route(p, "left", "right")); // 还能转身
            var q = Pack((v, j) => { if (v is "left" or "right") j["actions"]!.AsObject().Remove(clip); }); Assert.Null(Roam.Route(q, "left", "left", ("left", 2))); Assert.Contains(q.Validate().Warnings, w => w.Contains("一起提供"));
        }
    }

    [Fact] public void 文档里的逐帧写法读得懂()
    {
        var doc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "pet-assets.md")).ReplaceLineEndings("\n"); doc = doc[doc.IndexOf("真实步态有快有慢")..]; var at = doc.IndexOf("```json\n") + 8; var j = JsonNode.Parse(doc[at..doc.IndexOf("\n```", at)])!["actions"]!; foreach (var c in j.AsObject()) foreach (var f in c.Value!["frames"]!.AsArray()) f!["file"] = "idle/000.png";
        var p = Pack((v, m) => { if (v == "left") foreach (var k in new[] { "start", "walk", "stop" }) m["actions"]![k] = j[k]!.DeepClone(); }); var l = p.Views["left"]; Assert.Equal((2.1, 13.4, 6.7), (l.Actions["start"].Travel, l.Actions["walk"].Travel, l.Actions["stop"].Travel));
        var g = new Rig(p, "left"); g.V.Travel(Roam.Route(p, "left", "left", ("left", 9))!); g.Until("walk", 0); g.V.Halt(); g.Run(9000); Assert.Equal("left:idle", g.At); Assert.Equal(1, g.Seen.Count(s => s.Clip == "walk")); Assert.Equal([1], g.Seen.Where(s => s.Clip == "stop").Select(s => s.Index));
    }

    // ---- 位移 ----
    [Theory, InlineData(0), InlineData(1), InlineData(4)] public void 位移逐帧照清单累计_不是匀速(int loops)
    {
        var p = Pack(); var g = new Rig(p, "right"); g.V.Travel(Roam.Route(p, "right", "right", ("right", loops))!); g.Run(60_000); Assert.Equal("right:idle", g.At); double x = 0; var i = 0;
        var want = StartPx.Concat(Enumerable.Repeat(WalkPx, loops).SelectMany(a => a)).Concat(StopPx).ToList(); foreach (var s in g.Seen.Where(s => Roam.Moves(s.Clip))) { x += want[i++]; Assert.Equal(x, s.X, 9); } Assert.Equal(want.Count, i);
        Assert.Equal(Roam.Length(p.Views["right"], loops), g.X, 9); Assert.Equal(StartPx.Sum() + StopPx.Sum() + loops * WalkPx.Sum(), g.X, 9); Assert.All(g.Seen.SkipWhile(s => s.Clip != "start").Where(s => Roam.Moves(s.Clip)), s => Assert.True(s.Joined)); // 段与段之间不淡化，否则会有重影
    }
    [Fact] public void 向左为负_来回走能回到原处()
    { var p = Pack(); var g = new Rig(p, "right"); g.V.Travel(Roam.Route(p, "right", "left", ("right", 2), ("left", 2))!); g.Run(60_000); Assert.Equal("left:idle", g.At); Assert.Equal(0, g.X, 9); Assert.Equal(Roam.Length(p.Views["right"], 2), g.Seen.Max(s => s.X), 9); }
    [Fact] public void 只写了步幅的旧素材_位移与以前一样()
    {
        var p = PetPack.Load(pack.Dir); PetImport.WhyUnusable(p); var m = p.Views["left"]; var a = m.Actions["walk"]; var g = new Rig(p, "left"); g.V.Travel(Roam.Route(p, "left", "left", ("left", 3))!); g.Run(60_000); Assert.Equal(-3 * a.Stride, g.X, 9); double total = a.Frames.Sum(f => f.Ms);
        var w = g.Seen.Where(s => s.Clip == "walk").ToList(); for (var i = 0; i < w.Count; i++) Assert.Equal(-a.Stride * (i / a.Frames.Count + a.Frames.Take(i % a.Frames.Count).Sum(f => f.Ms) / total), w[i].X, 9); Assert.Equal(-3 * a.Stride, g.Seen.First(s => s.Clip == "settle").X, 9);
    }
    [Fact] public void 计时器总是迟到_整段也不会越拖越长()
    {
        var p = Pack(); var way = Roam.Route(p, "right", "right", ("right", 5))!; double Took(double late) { var g = new Rig(p, "right"); g.V.Travel(way); for (var i = 0; i < 5000 && g.Done == 0; i++) { g.Now = Math.Max(g.Now, g.P.NextDue!.Value + late); g.P.Tick(); } Assert.Equal(1, g.Done); return g.Now; } Assert.InRange(Took(14) - Took(0), 0, 14.001);
    }
    [Fact] public void 少一张图_它的位移并到下一张_总路程不变()
    {
        var p = Pack(files: d => File.Delete(Path.Combine(d, "right", "stop/006.png"))); var a = p.Views["right"].Actions["stop"]; Assert.Equal(StopPx.Length - 1, a.Frames.Count); Assert.Equal(StopPx.Sum(), a.Travel, 9); Assert.Equal(2.2 + .4, a.Frames[6].Forward, 9); Assert.Null(a.Enter); // 相位对不上了，改为走完一轮再收
        p = Pack(files: d => File.Delete(Path.Combine(d, "right", "walk/008.png"))); Assert.Equal(WalkPx.Sum(), p.Views["right"].Actions["walk"].Travel, 9);
    }

    // ---- 提起来再放下 ----
    [Fact] public void 位移不取整地累计_半路提起来放到别处_从新位置接着走()
    {
        var f = new Footing(); Assert.False(f.Walking); var x = 100; double run = 0; for (var i = 1; i <= 30; i++) { run = f.Step(1.3, x); x = f.Shown(run, x, false); Assert.Equal((int)Math.Round(100 + 1.3 * i), x); }
        var moved = run; for (var i = 0; i < 8; i++) { moved = f.Step(1.3, x); x += 25; f.MoveTo(x, 0, 2000); Assert.Equal(x, f.Shown(moved, x, true)); } // 提着的时候完全跟着手，她自己的步子不算
        x = 640; f.MoveTo(x, 0, 2000); Assert.Equal(641, f.Shown(f.Step(1.3, x), x, false)); Assert.Equal(643, f.Shown(f.Step(1.3, x), x, false)); // 从放下的地方往前，不回原来的路线
        f.Stand(); Assert.Equal(-2, f.Step(-2, 50)); Assert.Equal(48, f.Shown(-2, 50, false)); // 下一趟重新算
    }
    [Fact] public void 画面晚到时提起来_补上的帧不会把她拉回去()
    {
        var f = new Footing(); var a = f.Step(5, 100); f.Shown(a, 100, false); var b = f.Step(5, 105); var c = f.Step(5, 105); f.MoveTo(400, 0, 1000); Assert.Equal(405, f.Shown(b, 400, false)); Assert.Equal(410, f.Shown(c, 405, false)); // b、c 在提起之前就排了队
        Assert.Equal(700, f.Shown(f.Step(5, 700), 700, true)); Assert.Equal(705, f.Shown(f.Step(5, 700), 700, false));
    }
    [Fact] public void 放在屏幕边上_剩下的几步不走出去_本来就在外面的不拉回来()
    {
        var f = new Footing(); f.Shown(f.Step(0, 500), 500, false); f.MoveTo(990, 0, 1000); var x = 990; for (var i = 0; i < 9; i++) x = f.Shown(f.Step(4, x), x, false); Assert.Equal(1000, x); f.MoveTo(1030, 0, 1000); for (var i = 0; i < 3; i++) Assert.Equal(1030, f.Shown(f.Step(4, 1030), 1030, false)); f.MoveTo(3, 0, 1000); Assert.Equal(0, f.Shown(f.Step(-8, 3), 3, false));
    }

    // ---- 边界 ----
    [Fact] public void 起步和收步的距离也算进边界()
    {
        var p = Pack(); var m = p.Views["left"]; var least = Roam.Length(m, 0); var r = new Roam(new(4)); for (var i = 0; i < 400; i++) Assert.DoesNotContain(r.Next(p, "left", least - .01, least - .01)!, s => Roam.Moves(s.Clip));
        for (var i = 0; i < 400; i++) { var way = r.Next(p, "left", least + .01, 0)!; Assert.DoesNotContain(way, s => s.Clip == "walk"); if (way.Find(s => Roam.Moves(s.Clip)) is { } first) Assert.Equal("left", first.View); } // 只够起步和收步；走过去之后才有地方往回走
    }
    [Theory, InlineData(130), InlineData(300), InlineData(1800)] public void 随机走很久_每一帧都不出界(double room)
    {
        var p = Pack(); var r = new Roam(new(11)); var g = new Rig(p, "right"); var x = room / 3; int legs = 0, pairs = 0; for (var i = 0; i < 400; i++)
        {
            if (r.Next(p, g.V.Current, x, room - x) is not { } way) continue; var n = way.Count(s => s.Clip == "start"); legs += n; if (n > 1) pairs++; g.X = x; g.Seen.Clear(); Assert.True(g.V.Travel(way)); if (i % 5 == 4) { g.Run(i * 37 % 6000); g.V.Halt(); } g.Run(120_000); Assert.True(g.P.AtRest); Assert.All(g.Seen, s => Assert.InRange(s.X, -1e-6, room + 1e-6)); x = g.X;
        }
        Assert.True(legs > 150, $"{legs}"); if (room > 500) Assert.True(pairs > 30, $"{pairs}");
    }

    // ---- 途中点她 ----
    public static TheoryData<string, int> Phases() { var d = new TheoryData<string, int>(); for (var i = 0; i < StartPx.Length; i++) d.Add("start", i); for (var i = 0; i < WalkPx.Length; i++) d.Add("walk", i); return d; }
    [Theory, MemberData(nameof(Phases))] public void 每个相位点下去_都从对应的一帧接进收步_再趴下(string clip, int at)
    {
        var p = Pack(); var g = new Rig(p, "right"); g.V.Travel(Roam.Route(p, "right", "left", ("right", 6), ("left", 3))!); g.Until(clip, at); if (clip == "walk") { g.Run(1); g.Until("walk", at); } g.Run(20); var before = g.Seen.Count; g.V.Halt(); g.Run(10); Assert.Equal(before, g.Seen.Count); // 不打断正在显示的这一帧
        g.V.Halt(); g.Run(30_000); var map = clip == "walk" ? WalkToStop : StartToStop; var from = at; while (map[from] is null) from++; var s = g.Seen.Skip(before).ToList(); var enter = s.FindIndex(x => x.Clip == "stop"); Assert.Equal(from - at, enter); Assert.Equal(map[from], s[enter].Index); Assert.All(s.Take(enter), x => Assert.Equal(clip, x.Clip));
        Assert.Equal(StopPx.Skip(map[from]!.Value), s.Skip(enter).TakeWhile(x => x.Clip == "stop").Select((x, i) => Math.Round(x.X - s[enter + i - 1 < 0 ? 0 : enter + i - 1].X, 9)).Select((v, i) => i == 0 && enter == 0 ? StopPx[map[from]!.Value] : v)); // 位移也从那一帧接着算
        Assert.Equal("right:stop right:settle right:idle", string.Join(" ", s.Skip(enter).Select(x => $"{x.View}:{x.Clip}").Distinct())); Assert.Equal("right:idle", g.At); Assert.Equal(1, g.Done); Assert.All(s.Zip(s.Skip(1)).Where(z => Roam.Moves(z.Second.Clip)), z => Assert.InRange(z.Second.At - z.First.At, 61.9, 63.1)); // 节奏不断
    }
    [Fact] public void 起身和收步时点她_做完这一段就趴下()
    {
        var p = Pack(); var g = new Rig(p, "left"); g.V.Travel(Roam.Route(p, "left", "left", ("left", 6))!); g.Run(80); g.V.Halt(); g.Run(9000); Assert.Equal("left:rise left:settle left:idle", g.Clips); Assert.Equal(0, g.X);
        g = new(p, "left"); g.V.Travel(Roam.Route(p, "left", "right", ("left", 1))!); g.Until("stop", 7); g.V.Halt(); g.Run(9000); Assert.EndsWith("left:stop left:settle left:idle", g.Clips);
    }
    [Fact] public void 转到不能趴的方向时点她_继续转到能趴的一侧()
    {
        var p = Pack(); var g = new Rig(p, "right"); g.V.Travel(Roam.Route(p, "right", "left", ("left", 5))!); g.Until("turns.front", 2); g.V.Halt(); g.Run(9000); Assert.Equal("left:idle", g.At); Assert.Equal("right:rise right:turns.front front:idle front:turns.left left:idle left:settle left:idle", g.Clips); // 换清单时内部会先回待机，不上屏
        Assert.Equal("front:turns.left left:settle", Text(Roam.Down(p, "front", "right"))); Assert.Equal("front:turns.right right:settle", Text(Roam.Down(p, "front", "left")));
    }
    [Fact] public void 没写相位对应_走完一轮再收步()
    { var p = Pack((v, j) => j["actions"]!["stop"]?.AsObject().Remove("enter")); var g = new Rig(p, "right"); g.V.Travel(Roam.Route(p, "right", "right", ("right", 6))!); g.Until("walk", 2); g.V.Halt(); g.Run(30_000); Assert.Equal(WalkPx.Length, g.Seen.Count(s => s.Clip == "walk")); Assert.Equal(StopPx.Length, g.Seen.Count(s => s.Clip == "stop")); Assert.Equal("right:idle", g.At); }
}
