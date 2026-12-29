namespace KittyDesk.Tests;

/// <summary>
/// 在本机检查真实的多方向包：把 KITTY_DIANDIAN_MULTI 设为最外层有 pet.json（带 views）的文件夹。只读取，不复制进仓库；没设时跳过。
/// 数字是这份包的交付规格，换包时一起改。这里只查逻辑，画面要在窗口里看。
/// </summary>
public class LocalMultiPackTests : TempDir
{
    private const string Var = "KITTY_DIANDIAN_MULTI";
    private static string Source => Environment.GetEnvironmentVariable(Var)!;
    private string Pets => Path.Combine(Dir, "pets");
    private static IEnumerable<string> Files(string dir) => Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f)).Order();
    private (ImportResult R, PetPack P) Install() { var r = PetImport.Import(Source, Pets, At("2026-03-02 10:00")); Assert.Empty(r.Errors); var p = PetPack.Load(Path.Combine(Pets, r.Id!)); Assert.Null(PetImport.WhyUnusable(p)); return (r, p); }

    /// <summary>与窗口相同的接法。换方向时核对备好的图就是接下来要显示的那张。</summary>
    private sealed class Rig
    {
        public double Now; public readonly PetPlayer P; public readonly ViewSwitcher<string> V; public readonly List<(string View, string Action, int Index, double At)> Seen = []; private PetManifest _m;
        public Rig(PetPack pack, string view, bool reduced = false)
        {
            _m = pack.Views[view]; P = new(_m, () => Now, new(1)); V = new(P, (m, f, ready) => ready(File.Exists(Path.Combine(m.Dir, f)) ? f : null), (m, f, start) => { _m = m; start(); Assert.Equal(P.Action.Frames[P.Index].File, f); });
            V.SetPack(pack, view); P.SetMood(false, reduced, false); P.Changed += V.Pump; P.FrameShown += (a, i) => Seen.Add((Path.GetFileName(_m.Dir), a, i, Now)); P.SetActive(true);
        }
        public string At => $"{V.Current}:{P.Current}";
        public void Until(string at) { for (var i = 0; i < 2000 && At != at; i++) { Assert.NotNull(P.NextDue); Now = Math.Max(Now, P.NextDue!.Value); P.Tick(); } Assert.Equal(at, At); }
        public bool Do(string a) => V.Borrow(a, m => P.First(m, a, false), () => P.Interact(a)) || P.Interact(a);
        public void Reveal() { if (!V.Borrow("belly", P.FirstOfReveal, P.RevealBelly)) P.RevealBelly(); }
    }

    [LocalPackFact(Var)] public void 导入后规格不变_只缺说好的动作()
    {
        var before = Files(Source).ToList(); var (r, p) = Install(); Assert.True(p.Multi); Assert.Equal("right", p.Default); Assert.Equal(PetPack.Directions.Order(), p.Views.Keys.Order());
        string[] basic = ["blink", "idle", "petHead", "sleep"], side = [.. basic, "belly", "bellyRub", "lieDown", "paw", "rollBack", "stretch"];
        foreach (var (v, m) in p.Views)
        {
            Assert.Equal((416, 288, 160, 208.0, 264.0), (m.CanvasWidth, m.CanvasHeight, m.BodyHeight, m.Anchor.X, m.Anchor.Y)); Assert.Empty(m.Turns);
            Assert.Equal((v switch { "front" => basic, "back" => ["idle"], _ => side }).Order(), m.Actions.Keys.Order()); Assert.All(m.Actions.Keys, a => Assert.True(m.Has(a)));
        }
        Assert.Equal(["ear", "tail", "lookUp", "watch", "crouch", "pounce", "carry"], r.Warnings.Select(w => w[..w.IndexOf('：')])); Assert.All(r.Warnings, w => Assert.Contains("还没有素材", w)); Assert.Empty(r.Log); Assert.Empty(p.Log);
        var frames = p.Views.SelectMany(v => v.Value.Actions.Values.SelectMany(a => a.Frames).Select(f => $"{v.Key}/{f.File}")).ToList(); Assert.Equal((461, 380), (frames.Count, frames.Distinct().Count()));
        // 安装副本：清单和用到的图逐字节相同，没有多余文件；来源没有被动过
        Assert.Equal(frames.Distinct().Concat(p.Views.Keys.Select(v => v + "/pet.json")).Append("pet.json").Order(), Files(p.Dir)); foreach (var f in Files(p.Dir)) Assert.True(File.ReadAllBytes(Path.Combine(Source, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(p.Dir, f))), f); Assert.Equal(before, Files(Source));
        var back = p.Views["back"].Actions["idle"].Zones!; Assert.Null(back.Mouth); Assert.Null(back.Paw); Assert.Null(back.Head); Assert.NotNull(back.Rear);
    }

    [LocalPackFact(Var)] public void 每个动作按清单的顺序和帧长完整播一遍()
    {
        var (_, p) = Install();
        foreach (var (v, m) in p.Views) foreach (var (id, a) in m.Actions.Where(a => a.Key is not ("idle" or "sleep" or "belly")))
        {
            var g = new Rig(p, v); g.Seen.Clear(); g.P.Once(id, null); var t0 = g.Now; g.Until(v + (id is "lieDown" or "bellyRub" ? ":belly" : ":idle")); var s = g.Seen.Where(x => x.Action == id).ToList(); double at = t0;
            Assert.Equal(a.Frames.Count, s.Count); for (var i = 0; i < s.Count; i++) { Assert.Equal((v, i), (s[i].View, s[i].Index)); Assert.Equal(at, s[i].At, 3); at += a.Frames[i].Ms; } Assert.Equal(at, g.Now, 3);
        }
    }

    [LocalPackFact(Var)] public void 四向往返_借用动作_再回到选的方向()
    {
        var (_, p) = Install(); var g = new Rig(p, "right"); foreach (var v in new[] { "front", "left", "back", "right" }) { Assert.True(g.V.Select(v)); Assert.Equal(v + ":idle", g.At); }
        Assert.True(g.Do("paw")); g.V.Select("front"); g.V.Select("left"); g.V.Select("back"); Assert.Equal("right:paw", g.At); g.Until("back:idle"); // 动作途中选三次，只切到最后一个
        Assert.DoesNotContain(g.Seen, x => x is { View: "front", At: > 0 }); foreach (var a in new[] { "pounce", "carry", "lookUp", "watch", "blink" }) Assert.False(g.Do(a)); Assert.False(g.V.Can("pounce"));
        foreach (var from in new[] { "front", "back" }) { g.V.Select(from); Assert.True(g.Do("stretch")); Assert.Equal("right:stretch", g.At); g.Until(from + ":idle"); }
        Assert.True(g.Do("petHead")); Assert.Equal("right:petHead", g.At); g.Until("back:idle");
    }

    [LocalPackFact(Var)] public void 露肚子全程_先侧躺_揉完翻回()
    {
        var (_, p) = Install(); foreach (var reduced in new[] { false, true }) foreach (var from in PetPack.Directions)
        {
            var g = new Rig(p, from, reduced); var side = from == "left" ? "left" : "right"; g.Seen.Clear(); g.Reveal(); if (!reduced) { Assert.Equal(side + ":lieDown", g.At); Assert.Null(g.P.Action.Zones!.Belly); } g.Until(side + ":belly"); Assert.True(g.P.BellyUp);
            var z = p.Views[side].Actions["belly"].Zones!.Belly!; var (x, y) = (z.X + z.W / 2, z.Y + z.H / 2); Assert.Equal(Zone.Belly, GestureRecognizer.Hit(g.P.Zones, x, y, true, false)); Assert.True(g.P.Interact("bellyRub")); g.Until(side + ":belly");
            g.P.EndBelly(); g.Until(from + ":idle"); Assert.False(g.P.BellyUp); Assert.NotEqual(Zone.Belly, GestureRecognizer.Hit(g.P.Zones, x, y, false, false));
            var order = new List<string>(); foreach (var a in g.Seen.Select(s => s.Action).SkipWhile(a => a == "idle")) if (order.Count == 0 || order[^1] != a) order.Add(a);
            Assert.Equal(reduced ? ["belly", "bellyRub", "belly", "idle"] : ["lieDown", "belly", "bellyRub", "belly", "rollBack", "idle"], order);
        }
    }
}
