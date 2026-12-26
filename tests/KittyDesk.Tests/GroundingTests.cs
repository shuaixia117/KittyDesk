namespace KittyDesk.Tests;

/// <summary>脚底锚点落在任务栏上沿。画布在脚底线以下的留白允许伸到任务栏后面。</summary>
public class GroundingTests
{
    private static MonitorInfo Mon(double scale, int taskbar = 48, bool top = false) { int w = 2560, h = 1600, t = (int)(taskbar * scale); return new("A", new(0, 0, w, h), top ? new(0, t, w, h - t) : new(0, 0, w, h - t), scale, true); }
    private static PetManifest Pack(int h = 544, int body = 360, double anchor = 448) => new() { CanvasWidth = 896, CanvasHeight = h, BodyHeight = body, Anchor = new() { X = 462, Y = anchor } };
    /// <summary>窗口大小的算法与 PetWindow 相同。</summary>
    private static (int W, int H) Size(PetManifest m, double dip, double scale) { var k = dip / m.BodyHeight * scale; return ((int)(m.CanvasWidth * k), (int)(m.CanvasHeight * k)); }
    private static double FootY(PxRect r, PetManifest m) => r.Y + r.H * m.Anchor.Y / m.CanvasHeight;

    public static TheoryData<double, double, double> Cases() { var d = new TheoryData<double, double, double>(); foreach (var s in new[] { 1, 1.25, 1.5, 1.75, 2, 3 }) foreach (var h in new[] { 90.0, 140, 210, 280 }) foreach (var a in new[] { 448.0, 520, 400 }) d.Add(s, h, a); return d; }
    [Theory, MemberData(nameof(Cases))]
    public void 默认位置_脚底落在任务栏上沿(double scale, double dip, double anchor)
    {
        var m = Pack(anchor: anchor); var mon = Mon(scale); var (w, h) = Size(m, dip, scale); var r = ScreenMath.Restore(null, w, h, [mon], m.Foot);
        Assert.InRange(FootY(r, m) - mon.Work.Bottom, -1, 1); Assert.True(r.Right <= mon.Work.Right);
    }
    [Theory, MemberData(nameof(Cases))]
    public void 拖到底边_吸附和限位都以脚底为准(double scale, double dip, double anchor)
    {
        var m = Pack(anchor: anchor); var mon = Mon(scale); var (w, h) = Size(m, dip, scale); var foot = (int)Math.Round(h * m.Foot.Y);
        foreach (var off in new[] { 300, 12, 0, -12 }.Where(o => foot + o <= mon.Work.H)) { var r = ScreenMath.Settle(new(700, mon.Work.Bottom - foot - off, w, h), mon, m.Foot); Assert.InRange(FootY(r, m) - (mon.Work.Bottom - (off == 300 ? 300 : 0)), -1, 1); }
    }
    [Fact] public void 没有脚底锚点时_仍以画布底边为准()
    { var m = Pack(anchor: 0); var mon = Mon(1); var r = ScreenMath.Restore(null, 348, 211, [mon], m.Foot); Assert.Equal(mon.Work.Bottom, r.Bottom); }
    [Fact] public void 锚点写到画布外时_按画布底边处理() => Assert.Equal(1, Pack(anchor: 900).Foot.Y);

    [Theory, InlineData(140, 210, 1.5), InlineData(280, 90, 1), InlineData(140, 150, 1.25)]
    public void 改变体型_脚底锚点不动(double from, double to, double scale)
    {
        var m = Pack(); var mon = Mon(scale); var a = Size(m, from, scale); var b = Size(m, to, scale); var old = new PxRect(900, 500, a.W, a.H);
        var r = ScreenMath.KeepFoot(old, m.Foot, b.W, b.H, m.Foot, mon); Assert.InRange(FootY(r, m) - FootY(old, m), -1, 1); Assert.InRange(r.X + r.W * 462 / 896.0 - (old.X + old.W * 462 / 896.0), -1, 1);
    }
    [Fact] public void 换素材_锚点位置不同时脚底也不动()
    {
        var a = Pack(); var b = new PetManifest { CanvasWidth = 480, CanvasHeight = 360, BodyHeight = 265, Anchor = new() { X = 268, Y = 338 } }; var mon = Mon(1); var (w, h) = Size(a, 140, 1); var old = ScreenMath.Restore(null, w, h, [mon], a.Foot);
        var n = Size(b, 140, 1); var r = ScreenMath.KeepFoot(old, a.Foot, n.W, n.H, b.Foot, mon); Assert.InRange(FootY(r, b) - mon.Work.Bottom, -1, 1);
    }

    [Fact] public void 站在任务栏上时_任务栏或缩放变化后仍站在上面()
    {
        var m = Pack(); var before = Mon(1.5); var (w, h) = Size(m, 140, 1.5); var r = ScreenMath.Settle(new(300, 1400, w, h), before, m.Foot); var p = ScreenMath.Remember(r, [before], m.Foot); Assert.True(p.Grounded);
        foreach (var after in new[] { Mon(1), Mon(2), Mon(1.5, 0), Mon(1.5, 96), Mon(1.5, 48, true) }) { var (w2, h2) = Size(m, 140, after.Scale); var q = ScreenMath.Restore(p, w2, h2, [after], m.Foot); Assert.InRange(FootY(q, m) - after.Work.Bottom, -1, 1); Assert.Equal(300, q.X); }
    }
    [Fact] public void 放在半空时_不会被拉到任务栏上()
    { var m = Pack(); var mon = Mon(1); var r = new PxRect(300, 400, 348, 211); var p = ScreenMath.Remember(r, [mon], m.Foot); Assert.False(p.Grounded); Assert.Equal(r, ScreenMath.Restore(p, 348, 211, [mon], m.Foot)); }
    [Fact] public void 旧版记住的贴底位置_升级后脚底落到任务栏()
    {
        var m = Pack(); var mon = Mon(1); var p = System.Text.Json.JsonSerializer.Deserialize<PetPlacement>($$"""{"monitor":"A","dx":300,"dy":{{mon.Work.Bottom - 211}}}""", Json.Options)!; Assert.Null(p.Grounded);
        Assert.InRange(FootY(ScreenMath.Restore(p, 348, 211, [mon], m.Foot), m) - mon.Work.Bottom, -1, 1);
    }
}
