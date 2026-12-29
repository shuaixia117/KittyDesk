using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace KittyDesk.Core;

/// <summary>
/// 解码后的帧，按占用字节计。超出预算时先丢近期用不到的，再丢可能用到的；只剩正在播的动作时，丢最晚才会再用到的那帧。
/// 最后一条让比预算长的循环仍能命中大部分帧，普通的“最久没用”在这种情况下一帧都命中不了。
/// </summary>
public sealed class FrameCache<T>(long budget) where T : class
{
    public const long DefaultBudget = 96L << 20;
    private const int Lookahead = 6;
    private readonly Dictionary<string, (T Img, long Bytes)> _d = []; private readonly LinkedList<string> _lru = new();
    private IReadOnlyList<string> _clip = []; private HashSet<string> _inClip = [], _wanted = []; private bool _once;
    public long Budget => budget;
    public long Bytes { get; private set; }
    public int Count => _d.Count;
    /// <summary>正在播的动作的文件，按播放顺序。</summary>
    public IReadOnlyList<string> Clip { get => _clip; set { _clip = value; _inClip = [.. value]; Position = 0; _once = false; } }
    public int Position { get; set; }
    /// <summary>最近一次 <see cref="Missing"/> 的结果里，前几张是马上要用的，其余可以慢慢来。</summary>
    public int Urgent { get; private set; }

    public T? Get(string k) { if (!_d.TryGetValue(k, out var v)) return null; _lru.Remove(k); _lru.AddLast(k); return v.Img; }

    /// <summary>
    /// 该显示的帧还没解码好时，退而取它之前最近一张已经解码好的，但不倒回 after 及更早。
    /// 解码比播放慢时，每张解出来都已经过点；只等“正好那一帧”的话画面会一直不动。
    /// </summary>
    public (int Index, T Img)? Latest(int after)
    {
        for (var i = Position; i >= 0 && i < _clip.Count && (i > after || i == Position); i--) if (Get(_clip[i]) is { } b) return (i, b);
        return null;
    }

    public void Put(string k, T img, long bytes)
    {
        if (_d.Remove(k, out var old)) { Bytes -= old.Bytes; _lru.Remove(k); }
        _d[k] = (img, bytes); _lru.AddLast(k); Bytes += bytes;
        while (Bytes > budget && _d.Count > 1 && Victim(k) is { } v) { Bytes -= _d[v].Bytes; _d.Remove(v); _lru.Remove(v); }
    }

    /// <summary>只留正在播的和接下来可能用到的。走完一趟就趴很久，那么多方向的图不必一直占着内存。</summary>
    public void Trim() { foreach (var k in _lru.Where(k => !_inClip.Contains(k) && !_wanted.Contains(k)).ToList()) { Bytes -= _d[k].Bytes; _d.Remove(k); _lru.Remove(k); } }
    public void Clear() { _d.Clear(); _lru.Clear(); Bytes = 0; }

    private string? Victim(string keep)
    {
        foreach (var k in _lru) if (k != keep && !_wanted.Contains(k) && (_once || !_inClip.Contains(k))) return k;
        foreach (var k in _lru) if (k != keep && !_inClip.Contains(k)) return k;
        string? far = null; var seen = new HashSet<string>();
        for (var i = 0; i < _clip.Count; i++) { var k = _clip[(Position + i) % _clip.Count]; if (seen.Add(k) && k != keep && _d.ContainsKey(k)) far = k; }
        return far;
    }

    /// <summary>接下来该解码哪些帧，按需要的先后排列。放得下就整段备好，放不下只提前备一小段。</summary>
    /// <param name="likely">可能马上用到的其他动作，按先后排列。</param>
    /// <param name="once">这一段播完就换下一段。播过的帧不再要，快到末尾时接着备下一段的开头。</param>
    public List<string> Missing(long frameBytes, IEnumerable<string> likely, bool once = false)
    {
        _once = once;
        var room = (int)Math.Clamp(budget / Math.Max(1, frameBytes), 1, 10_000); var want = new List<string>(); var seen = new HashSet<string>();
        var fits = _inClip.Count <= room; var few = Math.Max(1, Math.Min(Lookahead, room - 1)); int left = once ? _clip.Count - Position : _clip.Count, span = fits ? left : Math.Min(left, few);
        for (var i = 0; i < span; i++) { var k = _clip[(Position + i) % _clip.Count]; if (seen.Add(k)) want.Add(k); }
        var most = fits ? room : once ? few : 0; foreach (var k in likely) { if (seen.Count >= most) break; if (seen.Add(k)) want.Add(k); }
        // 记住这批，腾地方时别把它们挤掉，否则会挤掉又重新解码，来回折腾。
        _wanted = seen; Urgent = want.Take(Lookahead).Count(k => !_d.ContainsKey(k)); want.RemoveAll(_d.ContainsKey); return want;
    }
}

/// <summary>
/// 后台解码。一条线程，没活时休眠。优先级保持普通：调低的话，仿真占满所有核心时会一直等不到时间，猫就不动了。
/// 结果经 post 回到界面线程。马上要用的一口气解完，提前备着的解一张歇一会儿：连着解几十张时，界面会卡住，正在播的反而漏帧。
/// 每次 Request 都替换整个待办，已经用不上的帧不再解码。坏帧只试一次。除解码外都在界面线程调用。
/// </summary>
public sealed class FrameLoader<T>(Action<Action> post) : IDisposable where T : class
{
    private readonly object _gate = new();
    private Func<string, T?> _decode = _ => null; private List<string> _want = []; private readonly HashSet<string> _busy = [], _bad = [];
    private int _gen, _rush; private Thread? _thread; private bool _stop;
    /// <summary>解码失败时第二个参数为空。</summary>
    public event Action<string, T?>? Loaded;

    public bool IsBad(string file) { lock (_gate) return _bad.Contains(file); }

    /// <summary>换素材或换尺寸。之前还没送达的结果全部作废。</summary>
    public void Reset(Func<string, T?> decode) { lock (_gate) { _gen++; _decode = decode; _want = []; _busy.Clear(); _bad.Clear(); } }

    /// <param name="urgent">前几张是马上要用的。</param>
    public void Request(IReadOnlyList<string> files, int urgent = int.MaxValue)
    {
        lock (_gate)
        {
            if (_stop) return;
            bool Free(string f) => !_busy.Contains(f) && !_bad.Contains(f); _want = [.. files.Where(Free)]; _rush = files.Take(urgent).Count(Free); if (_want.Count == 0) return;
            if (_thread is null) { _thread = new(Work) { IsBackground = true, Name = "帧解码" }; _thread.Start(); }
            Monitor.Pulse(_gate);
        }
    }

    private void Work()
    {
        long calm = 0; // 不急的话，下一张等到什么时候
        while (true)
        {
            string f; Func<string, T?> decode; int gen;
            lock (_gate)
            {
                while (!_stop) { if (_want.Count == 0) Monitor.Wait(_gate); else if (_rush == 0 && calm - Environment.TickCount64 is > 0 and var ms) Monitor.Wait(_gate, (int)ms); else break; }
                if (_stop) return;
                f = _want[0]; _want.RemoveAt(0); if (_rush > 0) _rush--; _busy.Add(f); decode = _decode; gen = _gen;
            }
            var start = Environment.TickCount64; T? img; try { img = decode(f); } catch { img = null; }
            var end = Environment.TickCount64; calm = end + Math.Clamp(2 * (end - start), 10, 60);
            post(() => { lock (_gate) { if (gen != _gen || _stop) return; _busy.Remove(f); if (img is null) _bad.Add(f); } Loaded?.Invoke(f, img); });
        }
    }

    public void Dispose() { lock (_gate) { _stop = true; Monitor.PulseAll(_gate); } }
}

/// <summary>动作切换时约 120 毫秒的交叉淡化。</summary>
public sealed class CrossFade
{
    public const double DurationMs = 120;
    private double _start = double.NegativeInfinity;
    public void Begin(double now, bool reduced) => _start = reduced ? double.NegativeInfinity : now;
    public void Cancel() => _start = double.NegativeInfinity;
    /// <summary>0 是旧画面，1 是新画面。</summary>
    public double Progress(double now) => Math.Clamp((now - _start) / DurationMs, 0, 1);

    /// <summary>
    /// 逐字节混合两张预乘 alpha 的图。两层图片各自调透明度会让猫身中途透出桌面，直接混合像素不会。
    /// </summary>
    public static void Lerp(ReadOnlySpan<byte> from, ReadOnlySpan<byte> to, Span<byte> dst, double t)
    {
        int w = (int)Math.Round(Math.Clamp(t, 0, 1) * 256), v = 256 - w;
        for (var i = 0; i < dst.Length; i++) dst[i] = (byte)((from[i] * v + to[i] * w + 128) >> 8);
    }
}

/// <summary>
/// 播放器按时间推进，图片可能还在解码。这里把“该到第几帧”压住，等画面真的换上才通知，球不会在爪子伸出之前先弹开。
/// </summary>
public sealed class FrameGate
{
    private readonly List<(string Action, int Index, double Mark)> _due = []; private int _serial;
    public event Action<string, int>? Presented;
    /// <summary>最近通知的那一帧登记时附带的数，例如它该在的位置。</summary>
    public double Mark { get; private set; } = double.NaN;

    public void Due(string action, int index, int serial, double mark = double.NaN) { if (serial != _serial) { _serial = serial; _due.Clear(); } _due.Add((action, index, mark)); }

    /// <summary>第 index 帧已经上屏，或者确定打不开、只能沿用上一帧。它之前来不及显示的帧一并补上通知。</summary>
    public void OnScreen(int index)
    {
        var n = _due.FindLastIndex(d => d.Index == index) + 1; if (n == 0) return;
        var ready = _due.GetRange(0, n); _due.RemoveRange(0, n); foreach (var (a, i, m) in ready) { Mark = m; Presented?.Invoke(a, i); }
    }
}

public static class Pixels
{
    /// <summary>从上往下第一行看得清的像素，也就是耳尖在哪一行。零星几根毛不算。整张透明时返回图高。</summary>
    public static int Top(ReadOnlySpan<byte> px, int w, int h)
    {
        for (var y = 0; y < h; y++) { var n = 0; for (var i = y * w * 4 + 3; i < (y + 1) * w * 4; i += 4) if (px[i] >= 128 && ++n >= 3) return y; }
        return h;
    }

    /// <summary>
    /// 按面积平均缩小预乘 alpha 的 32 位图。系统缩放器对调色板图可能只取最近的点，细毛会断、边缘会缺；自己算结果固定，也不会混进透明处的黑色。
    /// </summary>
    public static void Downscale(ReadOnlySpan<byte> src, int sw, int sh, Span<byte> dst, int dw, int dh)
    {
        if (dw > sw || dh > sh) throw new ArgumentException("只用于缩小。");
        if (dw == sw && dh == sh) { src[..(sw * sh * 4)].CopyTo(dst); return; }
        var s = MemoryMarshal.Cast<byte, uint>(src); var d = MemoryMarshal.Cast<byte, uint>(dst);
        var row = new Vector128<float>[dw + 1]; var acc = new Vector128<float>[dw + 1]; double kx = (double)dw / sw, ky = (double)dh / sh; var half = Vector128.Create(.5f);
        // 每个源像素最多落进两个目标像素，先算好落点和各占多少。
        var at = new int[sw]; var part = new float[sw * 2];
        for (var x = 0; x < sw; x++) { double a = x * kx, b = a + kx; var i = Math.Min((int)a, dw - 1); at[x] = i; var first = Math.Min(b, i + 1) - a; part[x * 2] = (float)first; part[x * 2 + 1] = (float)(kx - first); }
        for (int y = 0, o = 0; y < sh; y++)
        {
            var line = s.Slice(y * sw, sw); Array.Clear(row);
            for (var x = 0; x < sw; x++)
            {
                var c = line[x]; if (c == 0) continue;
                var v = Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalar(c).AsByte())).AsInt32());
                ref var r = ref row[at[x]]; r += v * part[x * 2]; if (part[x * 2 + 1] > 0) row[at[x] + 1] += v * part[x * 2 + 1];
            }
            double top = y * ky, end = top + ky; var w = (float)(Math.Min(end, o + 1) - top); for (var i = 0; i < dw; i++) acc[i] += row[i] * w;
            if (end < o + 1 - 1e-9 && y < sh - 1) continue;
            for (var i = 0; i < dw; i++) { var q = Vector128.ConvertToInt32(Vector128.Min(acc[i] + half, Vector128.Create(255f))); d[o * dw + i] = (uint)(q[0] | q[1] << 8 | q[2] << 16 | q[3] << 24); }
            if (++o >= dh) break; w = (float)(end - o); for (var i = 0; i < dw; i++) acc[i] = w > 0 ? row[i] * w : default;
        }
    }
}
