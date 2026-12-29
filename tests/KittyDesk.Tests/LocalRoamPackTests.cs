namespace KittyDesk.Tests;

/// <summary>
/// 在本机检查 tools/roam-pack/convert.py 生成的真实包：把 KITTY_DIANDIAN_ROAM 设为它的输出文件夹。只读取，不复制进仓库；没设时跳过。
/// 数字是这份素材的交付规格，换素材时一起改。这里只查逻辑，画面要在窗口里看。
/// </summary>
public class LocalRoamPackTests() : LocalWalkPack(Var)
{
    private const string Var = "KITTY_DIANDIAN_ROAM"; private const double Start = 100.575, Walk = 107.28, Stop = 113.985;
    [LocalPackFact(Var)] public void 左右两侧能走_正面背面只能路过()
    {
        var p = Install(); foreach (var v in new[] { "left", "right" })
        {
            var m = p.Views[v]; Assert.Equal((27, 20, 16, 29, 30), (m.Actions["rise"].Frames.Count, m.Actions["start"].Frames.Count, m.Actions["walk"].Frames.Count, m.Actions["stop"].Frames.Count, m.Actions["settle"].Frames.Count));
            Assert.Equal(Start, m.Actions["start"].Travel, 3); Assert.Equal(Walk, m.Actions["walk"].Travel, 3); Assert.Equal(Stop, m.Actions["stop"].Travel, 3); Assert.Equal(1250, m.Actions["start"].Frames.Sum(f => f.Ms)); Assert.Equal(1000, m.Actions["walk"].Frames.Sum(f => f.Ms));
            Assert.Equal(["back", "front"], m.Turns.Keys.Order()); Assert.All(m.Turns.Values, t => Assert.True(t.Standing && t.Frames.Count == 17)); Assert.True(m.Has("belly") && m.Has("rollBack")); // 原有动作都在
        }
        foreach (var v in new[] { "front", "back" }) { var m = p.Views[v]; Assert.False(m.Has("rise") || m.Has("settle")); Assert.Equal(["left", "right"], m.Turns.Keys.Order()); Assert.Null(Roam.Route(p, "right", v)); Assert.Null(Roam.Route(p, v, "right")); }
        Assert.True(Roam.Possible(p));
    }
    [LocalPackFact(Var)] public void 完整闭环_向右走_经正面转身_向左走_趴下()
    {
        var p = Install(); var g = new Rig(p, "right"); var way = Roam.Route(p, "right", "left", ("right", 3), ("left", 3))!; Assert.True(g.V.Travel(way)); g.Run(() => g.V.Current == "left" && g.P.AtRest); Assert.Equal(0, g.X, 6); Assert.Equal(Start + 3 * Walk + Stop, g.Seen.Max(s => s.X), 2);
        Assert.Equal("right:rise right:start right:walk right:stop right:turns.front front:turns.left left:start left:walk left:stop left:settle left:idle", g.Clips);
        Continuous(p, g.Seen);
    }
    [LocalPackFact(Var)] public void 走到任何一帧点她_都能接进收步_再趴下()
    {
        var p = Install(); foreach (var v in new[] { "left", "right" }) foreach (var (clip, n) in new[] { ("start", 20), ("walk", 16) }) for (var i = 0; i < n; i++)
        {
            var g = new Rig(p, v); g.V.Travel(Roam.Route(p, v, v, (v, 5))!); g.Run(() => g.P.Current == clip && g.P.Index == i); var k = g.Seen.Count; g.V.Halt(); g.Run(() => g.P.AtRest); var s = g.Seen.Skip(k).ToList(); var e = s.FindIndex(x => x.Clip == "stop"); Assert.InRange(e, 0, clip == "walk" ? 3 : 18);
            var from = g.Seen[k + e - 1]; Assert.True(s[e].Index == 0 || s[e].Index >= 26 || s[e].Index == from.Index + (clip == "walk" ? 1 : -3), $"{v} {clip} {i} → {s[e].Index}"); // 同一相位的下一帧，或者刚要迈步就停住
            Assert.Equal(["stop", "settle", "idle"], s.Skip(e).Select(x => x.Clip).Distinct()); Assert.Equal(v, g.V.Current);
        }
    }
}
