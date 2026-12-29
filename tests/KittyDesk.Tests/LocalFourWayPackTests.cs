namespace KittyDesk.Tests;

/// <summary>
/// 四个方向都能起身和趴下的真实包，用素材自带的脚本生成，再把 KITTY_DIANDIAN_FOUR 设为它的输出文件夹。没设时跳过。
/// 正面、背面只能路过的旧包见 <see cref="LocalRoamPackTests"/>，两份分开检查。
/// </summary>
public class LocalFourWayPackTests() : LocalWalkPack(Var)
{
    private const string Var = "KITTY_DIANDIAN_FOUR"; private const double Start = 100.575, Walk = 107.28, Stop = 113.985;
    private static string Text(IEnumerable<RoamStep>? r) => r is null ? "没有" : string.Join(" ", r.Select(s => $"{s.View}:{s.Clip}"));
    private static IEnumerable<string> Beside(string v) => PetPack.Directions.Where(d => PetPack.Steps(v, d) == 1);

    [LocalPackFact(Var)] public void 四个方向都能起身和趴下_八段转身都站着()
    {
        var p = Install(); Assert.Equal(PetPack.Directions.Order(), p.Views.Keys.Order()); var turns = 0;
        foreach (var (v, m) in p.Views)
        {
            Assert.Equal((27, 30), (m.Actions["rise"].Frames.Count, m.Actions["settle"].Frames.Count)); Assert.Equal(Beside(v).Order(), m.Turns.Keys.Order());
            foreach (var t in m.Turns.Values) { turns++; Assert.True(t.Standing); Assert.Equal((17, 1062), (t.Frames.Count, t.Frames.Sum(f => f.Ms))); }
            Assert.Equal(v is "left" or "right", m.Has("walk")); if (!m.Has("walk")) continue;
            Assert.Equal((20, 16, 29), (m.Actions["start"].Frames.Count, m.Actions["walk"].Frames.Count, m.Actions["stop"].Frames.Count)); Assert.Equal(Start, m.Actions["start"].Travel, 3); Assert.Equal(Walk, m.Actions["walk"].Travel, 3); Assert.Equal(Stop, m.Actions["stop"].Travel, 3); Assert.True(m.Has("belly") && m.Has("stretch") && m.Has("paw"));
        }
        Assert.Equal(8, turns); Assert.True(Roam.Possible(p)); foreach (var via in PetPack.Directions) foreach (var a in Beside(via)) foreach (var b in Beside(via)) Assert.True(p.Repeats(a, via, b), $"{a}→{via}→{b}"); // 每个方向的转身首尾都是同一张站姿
    }

    [LocalPackFact(Var)] public void 任意两个方向之间都到得了_接缝连得上_中间那张站姿只显示一次()
    {
        var p = Install(); var pairs = 0; foreach (var a in PetPack.Directions) foreach (var b in PetPack.Directions)
        {
            if (a == b) continue; pairs++; var way = Roam.Route(p, a, b)!; Assert.Equal(PetPack.Steps(a, b) == 1 ? 3 : 4, way.Count); Assert.Equal((a, "rise", b, "settle"), (way[0].View, way[0].Clip, way[^1].View, way[^1].Clip));
            var g = new Rig(p, a); Assert.True(g.V.Travel(way)); g.Run(() => g.P.AtRest); Assert.Equal((b, b, 1), (g.V.Current, g.V.Selected, g.Done)); Assert.Equal(0, g.X); Continuous(p, g.Seen); var s = g.Seen;
            for (var i = 0; i + 1 < s.Count; i++) if (s[i].Clip.StartsWith("turns.") && s[i + 1].Clip.StartsWith("turns.")) Assert.True(Difference(s[i].File, s[i + 1].File) > .5, $"{s[i].File} 之后停了一帧");
        }
        Assert.Equal(12, pairs);
    }

    [LocalPackFact(Var)] public void 完整过程_正面起身_侧走_转到背面趴下_再起身_反向走_回到正面()
    {
        var p = Install(); var g = new Rig(p, "front"); g.V.Travel(Roam.Route(p, "front", "back", ("right", 3))!); g.Run(() => g.P.AtRest); Assert.Equal("back", g.V.Current); Assert.Equal(Start + 3 * Walk + Stop, g.X, 2);
        Assert.Equal("front:rise front:turns.right right:start right:walk right:stop right:turns.back back:settle back:idle", g.Clips); Continuous(p, g.Seen); g.Seen.Clear();
        g.V.Travel(Roam.Route(p, "back", "front", ("left", 3))!); g.Run(() => g.P.AtRest); Assert.Equal("front", g.V.Current); Assert.Equal(0, g.X, 2); Assert.Equal(2, g.Done);
        Assert.Equal("back:rise back:turns.left left:start left:walk left:stop left:turns.front front:settle front:idle", g.Clips); Continuous(p, g.Seen);
    }

    [LocalPackFact(Var)] public void 起步和走路的每一帧点她_接进收步_就在这一侧趴下()
    {
        var p = Install(); foreach (var v in new[] { "left", "right" }) foreach (var (clip, n) in new[] { ("start", 20), ("walk", 16) }) for (var i = 0; i < n; i++)
        {
            var g = new Rig(p, v); g.V.Travel(Roam.Route(p, v, "back", (v, 5))!); g.Run(() => g.P.Current == clip && g.P.Index == i); var k = g.Seen.Count; g.V.Halt(); g.Run(() => g.P.AtRest); var s = g.Seen.Skip(k).ToList(); var e = s.FindIndex(x => x.Clip == "stop"); Assert.InRange(e, 0, clip == "walk" ? 3 : 18);
            var from = g.Seen[k + e - 1]; Assert.True(s[e].Index == 0 || s[e].Index >= 26 || s[e].Index == from.Index + (clip == "walk" ? 1 : -3), $"{v} {clip} {i} → {s[e].Index}"); // 同一相位的下一帧，或者刚要迈步就停住
            Assert.Equal(["stop", "settle", "idle"], s.Skip(e).Select(x => x.Clip).Distinct()); Assert.Equal((v, 1), (g.V.Current, g.Done)); Continuous(p, g.Seen);
        }
    }

    [LocalPackFact(Var)] public void 起身和转身的每一帧点她_做完这一段就趴下_正面背面也能()
    {
        var p = Install(); foreach (var a in PetPack.Directions) foreach (var b in Beside(a))
        {
            for (var i = 0; i < 27; i += 2) Stop(a, b, "rise", i, a); for (var i = 0; i < 17; i++) Stop(a, b, "turns." + b, i, b);
        }
        void Stop(string from, string to, string clip, int at, string rest)
        {
            var g = new Rig(p, from); g.V.Travel(Roam.Route(p, from, PetPack.Directions.First(d => PetPack.Steps(d, from) == 2), to)!); Assert.Equal(p.Views[from].Turns[to], g.V.Ahead.First().Clip); // 本来要一直转到对面
            g.Run(() => g.P.Current == clip && g.P.Index == at); var k = g.Seen.Count; g.V.Halt(); g.Run(() => g.P.AtRest); Assert.Equal((rest, 1), (g.V.Current, g.Done)); Assert.Equal(["settle", "idle"], g.Seen.Skip(k).Select(x => x.Clip).Where(c => c != clip).Distinct()); Assert.Equal(0, g.X); Continuous(p, g.Seen);
        }
    }

    [LocalPackFact(Var)] public void 提醒要做的动作这一侧没有_起身转过去再做_不直接换图()
    {
        var p = Install(); foreach (var v in new[] { "front", "back" }) foreach (var act in new[] { "stretch", "paw" })
        {
            var g = new Rig(p, v); var cut = 0; g.V.Switched += (_, turned) => { if (!turned) cut++; }; g.V.Travel(Roam.Route(p, v, v, ("right", 4))!); g.Run(() => g.P.Current == "walk"); g.V.Halt(); g.Run(() => g.P.AtRest); Assert.Equal("right", g.V.Current); // 走着的时候来了提醒：先停稳趴下
            Assert.False(g.V.Borrow(act, m => g.P.First(m, act, false), () => g.P.Interact(act, false))); Assert.True(g.P.Interact(act, false)); g.Run(() => g.P.AtRest); // 侧面本来就会
            g = new Rig(p, v); g.V.Switched += (_, turned) => { if (!turned) cut++; }; Assert.True(g.V.Borrow(act, m => g.P.First(m, act, false), () => g.P.Interact(act, false))); g.Run(() => g.P.Current == act); g.Run(() => g.P.AtRest);
            var side = g.V.Current; Assert.Contains(side, new[] { "left", "right" }); Assert.Equal($"{v}:rise {v}:turns.{side} {side}:settle {side}:idle {side}:{act} {side}:idle", g.Clips); Assert.Equal(0, cut); Continuous(p, g.Seen[..g.Seen.FindIndex(s => s.Clip == act)]);
        }
    }

    [LocalPackFact(Var)] public void 要睡觉时背对着人_背面没有这个动作_转到侧面再睡()
    {
        var p = Install(); foreach (var v in PetPack.Directions)
        {
            var g = new Rig(p, v); Assert.True(g.V.Reaches("sleep")); g.P.SetMood(true, false, false); Assert.Equal(!p.Views[v].Has("sleep"), g.V.Seek("sleep")); g.Run(() => g.P.Current == "sleep" && !g.V.Traveling); Assert.Equal(v == "back" ? "right" : v, g.V.Current); if (v == "back") Assert.Equal("back:rise back:turns.right right:settle right:sleep", g.Clips);
        }
    }

    [LocalPackFact(Var)] public void 不点她_自己走很久_四个方向都趴过_八段转身都用到_不出界()
    {
        var p = Install(); const double room = 1700; double x = 600; var r = new Roam(new(20)); var g = new Rig(p, "front"); var rests = new Dictionary<string, int>(); var turns = new HashSet<string>(); var walks = new Dictionary<string, int>(); var cut = 0; g.V.Switched += (_, turned) => { if (!turned) cut++; };
        for (var i = 0; i < 400; i++)
        {
            var from = g.V.Current; var way = r.Next(p, from, x, room - x)!; g.X = x; g.Seen.Clear(); Assert.True(g.V.Travel(way)); g.Run(() => g.P.AtRest); Assert.Equal(way[^1].View, g.V.Current); Assert.All(g.Seen, s => Assert.InRange(s.X, -1e-6, room + 1e-6)); x = g.X;
            rests[g.V.Current] = rests.GetValueOrDefault(g.V.Current) + 1; foreach (var s in way) { if (s.Clip.StartsWith("turns.")) turns.Add(s.View + s.Clip); if (s.Clip == "walk") walks[s.View] = walks.GetValueOrDefault(s.View) + 1; } Assert.Equal(("rise", from), (way[0].Clip, way[0].View)); if (i < 40) Continuous(p, g.Seen);
        }
        Assert.Equal((400, 0, 8, 4), (g.Done, cut, turns.Count, rests.Count)); Assert.All(rests.Values, n => Assert.True(n >= 15, string.Join(" ", rests))); Assert.All(walks.Values, n => Assert.True(n > 80, string.Join(" ", walks))); Assert.True(rests["front"] > rests["back"]);
    }
}
