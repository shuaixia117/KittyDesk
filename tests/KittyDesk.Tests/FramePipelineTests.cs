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
}
