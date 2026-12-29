using System.Collections.Concurrent;
namespace KittyDesk.Tests;

public class FramePipelineTests
{
    private static string[] Clip(int n, string p = "a") => [.. Enumerable.Range(0, n).Select(i => $"{p}{i}")];

    [Fact] public void 缓存按字节算_小帧可超过60张()
    { var c = new FrameCache<object>(48L << 20); foreach (var k in Clip(144)) c.Put(k, k, 200_000); Assert.Equal(144, c.Count); }
    [Fact] public void 缓存按字节算_大帧不超预算()
    { var c = new FrameCache<object>(48L << 20); foreach (var k in Clip(60)) { c.Put(k, k, 3_000_000); Assert.True(c.Bytes <= c.Budget); } Assert.True(c.Count >= 14); }
    [Fact] public void 默认预算放得下150缩放的6秒待机() => Assert.True(420L * 315 * 4 * 144 <= FrameCache<object>.DefaultBudget);
    [Fact] public void 重复放入同一帧不重复计数() { var c = new FrameCache<object>(1000); c.Put("a", "a", 400); c.Put("a", "a", 400); Assert.Equal((1, 400L), (c.Count, c.Bytes)); c.Put("b", "b", 400); Assert.NotNull(c.Get("a")); }
    [Fact] public void 循环比预算长时_多数帧仍命中()
    {
        var c = new FrameCache<object>(100 * 10); var clip = Clip(120); c.Clip = clip; var miss = 0;
        for (var n = 0; n < 120 * 6; n++) { c.Position = n % 120; if (c.Get(clip[c.Position]) is null) { if (n >= 240) miss++; c.Put(clip[c.Position], "x", 10); } Assert.True(c.Bytes <= 1000); }
        Assert.True(miss <= 480 * .25, $"未命中 {miss}/480"); // 纯 LRU 会是 480/480
    }
    [Fact] public void 先淘汰别的动作_正在播的留下()
    { var c = new FrameCache<object>(100); foreach (var k in Clip(5, "old")) c.Put(k, k, 10); c.Clip = Clip(8); foreach (var k in c.Clip) c.Put(k, k, 10); Assert.All(c.Clip, k => Assert.NotNull(c.Get(k))); }

    [Fact] public void 预解码_放得下就整段备好_再备可能用到的()
    { var c = new FrameCache<object>(100) { Clip = Clip(4) }; c.Position = 2; c.Put("a3", "x", 10); Assert.Equal(["a2", "a0", "a1", "b0", "b1"], c.Missing(10, ["b0", "b1"])); }
    [Fact] public void 预解码_放不下时只提前一小段_且不会把自己挤掉()
    {
        var c = new FrameCache<object>(100 * 10) { Clip = Clip(240) }; var decoded = 0;
        for (var n = 0; n < 240 * 5; n++) { c.Position = n % 240; var miss = c.Missing(10, ["b0"]); Assert.InRange(miss.Count, 0, 6); foreach (var k in miss) { c.Put(k, k, 10); if (n >= 480) decoded++; } Assert.NotNull(c.Get(c.Clip[c.Position])); Assert.True(c.Bytes <= c.Budget); }
        Assert.True(decoded <= 720 * .75, $"重解码 {decoded}/720"); // 放得下 100/240，理论下限约 58%
    }
    [Fact] public void 只播一轮的动作_播过的不再要_接着备下一段()
    {
        var c = new FrameCache<object>(100) { Clip = Clip(4) }; c.Position = 2; Assert.Equal(["a2", "a3", "b0", "b1"], c.Missing(10, ["b0", "b1"], true)); Assert.Equal(4, c.Urgent); c.Put("a2", "x", 10); Assert.Equal(["a3", "b0", "b1"], c.Missing(10, ["b0", "b1"], true)); Assert.Equal(3, c.Urgent);
        c = new(100) { Clip = Clip(30) }; c.Position = 27; Assert.Equal(["a27", "a28", "a29", "b0", "b1", "b2"], c.Missing(10, Clip(9, "b"), true)); // 整段放不下，也接得上下一段的开头
        c = new(100) { Clip = Clip(10) }; foreach (var k in c.Clip) c.Put(k, k, 10); c.Position = 6; c.Missing(10, Clip(6, "b"), true); foreach (var k in Clip(6, "b")) c.Put(k, k, 10); Assert.All(Clip(10).Skip(6), k => Assert.NotNull(c.Get(k))); Assert.All(Clip(6, "b"), k => Assert.NotNull(c.Get(k))); Assert.Null(c.Get("a0")); // 腾地方先丢播过的
    }
    [Fact] public void 耳尖在第几行_零星几根毛不算()
    { const int w = 20, h = 12; var px = new byte[w * h * 4]; void Dot(int x, int y, byte a) => px[(y * w + x) * 4 + 3] = a; Assert.Equal(h, Pixels.Top(px, w, h)); Dot(4, 2, 255); Dot(9, 2, 255); for (var x = 0; x < w; x++) Dot(x, 3, 90); Assert.Equal(h, Pixels.Top(px, w, h)); for (var x = 5; x < 8; x++) Dot(x, 5, 200); Assert.Equal(5, Pixels.Top(px, w, h)); }
    [Fact] public void 走完一趟只留接下来用得到的()
    { var c = new FrameCache<object>(1000) { Clip = Clip(3) }; foreach (var k in Clip(3).Concat(Clip(4, "b")).Concat(Clip(9, "旧"))) c.Put(k, k, 10); c.Missing(10, Clip(4, "b")); c.Trim(); Assert.Equal((7, 70L), (c.Count, c.Bytes)); Assert.All(Clip(3).Concat(Clip(4, "b")), k => Assert.NotNull(c.Get(k))); c.Put("新", "新", 10); Assert.Equal(80, c.Bytes); }
    [Fact] public void 提前备着的解一张歇一会儿_马上要用的不等()
    {
        var at = new ConcurrentQueue<(string F, long T)>(); var w = System.Diagnostics.Stopwatch.StartNew(); using var l = new FrameLoader<string>(a => a()); l.Reset(f => { at.Enqueue((f, w.ElapsedMilliseconds)); return f; }); l.Request(["a", "b", "c", "d", "e"], 2); Assert.True(SpinWait.SpinUntil(() => at.Count == 5, 5000));
        var t = at.ToList(); Assert.Equal(["a", "b", "c", "d", "e"], t.Select(x => x.F)); for (var i = 2; i < 5; i++) Assert.True(t[i].T - t[i - 1].T >= 8, string.Join(" ", t)); // 后三张之间都歇过
        var slow = new ManualResetEventSlim(); long asked = 0, began = 0; for (var tries = 0; tries < 5 && (tries == 0 || began - asked > 30); tries++)
        {
            slow.Reset(); l.Reset(f => { if (f == "急") { began = w.ElapsedMilliseconds; slow.Set(); } else Thread.Sleep(40); return f; }); var got = new ManualResetEventSlim(); void On(string f, string? _) { if (f == "慢") got.Set(); } l.Loaded += On; l.Request(["慢", "后"], 0); Assert.True(got.Wait(5000)); l.Loaded -= On; asked = w.ElapsedMilliseconds; l.Request(["急"], 1); Assert.True(slow.Wait(5000));
        }
        Assert.InRange(began - asked, 0, 30); // 歇着的时候来了急的，马上解
    }
    [Fact] public void 单帧就超预算时仍能显示() { var c = new FrameCache<object>(10) { Clip = Clip(3) }; foreach (var k in c.Clip) { c.Put(k, k, 50); Assert.NotNull(c.Get(k)); } Assert.Equal(1, c.Count); Assert.Single(c.Missing(50, [])); }

    [Fact] public void 解码不占用调用线程_且完成后投递回来()
    {
        using var gate = new ManualResetEventSlim(); var posted = new BlockingCollection<Action>(); var caller = Environment.CurrentManagedThreadId; var worker = 0; var got = new List<string>();
        var l = new FrameLoader<string>(posted.Add); l.Loaded += (f, _) => { Assert.Equal(caller, Environment.CurrentManagedThreadId); got.Add(f); };
        l.Reset(f => { worker = Environment.CurrentManagedThreadId; gate.Wait(3000); return f; });
        var t = System.Diagnostics.Stopwatch.StartNew(); l.Request(["a", "b"]); Assert.True(t.ElapsedMilliseconds < 1000, $"阻塞了 {t.ElapsedMilliseconds} ms"); Assert.Empty(got);
        gate.Set(); while (got.Count < 2) { Assert.True(posted.TryTake(out var a, 5000)); a(); }
        Assert.NotEqual(caller, worker); Assert.Equal(["a", "b"], got);
    }
    [Fact] public void 换了目标后不再解码旧请求_换素材后旧结果作废()
    {
        using var gate = new SemaphoreSlim(0); var posted = new BlockingCollection<Action>(); var log = new ConcurrentQueue<string>(); var got = new List<string>();
        var l = new FrameLoader<string>(posted.Add); l.Loaded += (f, v) => got.Add(v!); l.Reset(f => { log.Enqueue(f); gate.Wait(3000); return "旧" + f; });
        l.Request(["a", "b", "c"]); Assert.True(SpinWait.SpinUntil(() => log.Count == 1, 3000));
        l.Request(["c"]); l.Reset(f => { log.Enqueue(f); return "新" + f; }); l.Request(["d"]); gate.Release(5);
        while (got.Count < 1) { Assert.True(posted.TryTake(out var x, 5000)); x(); }
        Assert.Equal(["新d"], got); Assert.Equal(["a", "d"], log);
    }
    [Fact] public void 坏帧只试一次_不反复解码()
    {
        var posted = new BlockingCollection<Action>(); var n = 0; var got = 0; var l = new FrameLoader<string>(posted.Add); l.Loaded += (_, v) => { Assert.Null(v); got++; };
        l.Reset(_ => { Interlocked.Increment(ref n); throw new IOException(); }); l.Request(["x"]); Assert.True(posted.TryTake(out var a, 5000)); a(); l.Request(["x"]);
        Assert.False(posted.TryTake(out _, 200)); Assert.Equal((1, 1), (n, got));
    }

    [Fact] public void 切换动作淡化120毫秒_减少动态时直接切()
    {
        var f = new CrossFade(); Assert.Equal(1, f.Progress(0)); f.Begin(1000, false); Assert.Equal(0, f.Progress(1000)); Assert.Equal(.5, f.Progress(1060), 3); Assert.Equal(1, f.Progress(1120));
        f.Begin(2000, true); Assert.Equal(1, f.Progress(2000));
    }
    [Fact] public void 淡化中途猫身保持不透明()
    {
        // 预乘 alpha：两张图都不透明的地方混合后仍不透明，只在一张里有的地方半透明。
        byte[] a = [200, 100, 0, 255, 80, 80, 80, 255, 0, 0, 0, 0], b = [0, 100, 200, 255, 0, 0, 0, 0, 60, 60, 60, 255], d = new byte[12];
        CrossFade.Lerp(a, b, d, .5); Assert.Equal(255, d[3]); Assert.InRange(d[0], 99, 101); Assert.InRange(d[7], 127, 128); Assert.InRange(d[11], 127, 128);
        CrossFade.Lerp(a, b, d, 0); Assert.Equal(a, d); CrossFade.Lerp(a, b, d, 1); Assert.Equal(b, d);
    }

    [Fact] public void 位置和帧一起排队_画面晚到时位置也晚到()
    {
        var g = new FrameGate(); var seen = new List<(int, double)>(); g.Presented += (_, i) => seen.Add((i, g.Mark)); g.Due("walk", 0, 1, 10); g.Due("walk", 1, 1, 16.7); g.Due("walk", 2, 1, 23.4); g.OnScreen(1); Assert.Equal([(0, 10.0), (1, 16.7)], seen); g.OnScreen(1); Assert.Equal(2, seen.Count); g.OnScreen(2); Assert.Equal((2, 23.4), seen[^1]);
        g.Due("walk", 3, 1, 30.1); g.Due("stop", 5, 2, 36.8); g.OnScreen(5); Assert.Equal((5, 36.8), seen[^1]); Assert.Equal(4, seen.Count); // 换到下一段时没来得及显示的不补，位置已经累计在后一帧里
    }
}
