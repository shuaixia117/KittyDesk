namespace KittyDesk.Core;

/// <summary>
/// 解码后的帧，按占用字节计。超出预算时先丢别的动作里最久没用的；只剩正在播的动作时，丢最晚才会再用到的那帧。
/// 后一条让比预算长的循环仍能命中大部分帧，普通的“最久没用”在这种情况下一帧都命中不了。
/// </summary>
public sealed class FrameCache<T>(long budget) where T : class
{
    public const long DefaultBudget = 96L << 20;
    private const int Lookahead = 6;
    private readonly Dictionary<string, (T Img, long Bytes)> _d = []; private readonly LinkedList<string> _lru = new();
    private IReadOnlyList<string> _clip = []; private HashSet<string> _inClip = [];
    public long Budget => budget;
    public long Bytes { get; private set; }
    public int Count => _d.Count;
    /// <summary>正在播的动作的文件，按播放顺序。</summary>
    public IReadOnlyList<string> Clip { get => _clip; set { _clip = value; _inClip = [.. value]; Position = 0; } }
    public int Position { get; set; }

    public T? Get(string k) { if (!_d.TryGetValue(k, out var v)) return null; _lru.Remove(k); _lru.AddLast(k); return v.Img; }

    public void Put(string k, T img, long bytes)
    {
        if (_d.Remove(k, out var old)) { Bytes -= old.Bytes; _lru.Remove(k); }
        _d[k] = (img, bytes); _lru.AddLast(k); Bytes += bytes;
        while (Bytes > budget && _d.Count > 1 && Victim(k) is { } v) { Bytes -= _d[v].Bytes; _d.Remove(v); _lru.Remove(v); }
    }

    public void Clear() { _d.Clear(); _lru.Clear(); Bytes = 0; }

    private string? Victim(string keep)
    {
        foreach (var k in _lru) if (k != keep && !_inClip.Contains(k)) return k;
        string? far = null; var seen = new HashSet<string>();
        for (var i = 0; i < _clip.Count; i++) { var k = _clip[(Position + i) % _clip.Count]; if (seen.Add(k) && k != keep && _d.ContainsKey(k)) far = k; }
        return far;
    }

    /// <summary>接下来该解码哪些帧，按需要的先后排列。放得下就整段备好，放不下只提前备一小段。likely 是可能马上用到的其他动作。</summary>
    public List<string> Missing(long frameBytes, IEnumerable<string> likely)
    {
        var room = (int)Math.Clamp(budget / Math.Max(1, frameBytes), 1, 10_000); var want = new List<string>(); var seen = new HashSet<string>();
        var span = _inClip.Count <= room ? _clip.Count : Math.Min(_clip.Count, Math.Max(1, Math.Min(Lookahead, room - 1)));
        for (var i = 0; i < span; i++) { var k = _clip[(Position + i) % _clip.Count]; if (seen.Add(k)) want.Add(k); }
        if (_inClip.Count <= room) foreach (var k in likely) { if (seen.Count >= room) break; if (seen.Add(k)) want.Add(k); }
        want.RemoveAll(_d.ContainsKey); return want;
    }
}

/// <summary>
/// 后台解码。一条低优先级线程，没活时休眠；结果经 post 回到界面线程。
/// 每次 Request 都替换整个待办，已经用不上的帧不再解码。坏帧只试一次。除解码外都在界面线程调用。
/// </summary>
public sealed class FrameLoader<T>(Action<Action> post) : IDisposable where T : class
{
    private readonly object _gate = new();
    private Func<string, T?> _decode = _ => null; private List<string> _want = []; private readonly HashSet<string> _busy = [], _bad = [];
    private int _gen; private Thread? _thread; private bool _stop;
    /// <summary>解码失败时第二个参数为空。</summary>
    public event Action<string, T?>? Loaded;

    /// <summary>换素材或换尺寸。之前还没送达的结果全部作废。</summary>
    public void Reset(Func<string, T?> decode) { lock (_gate) { _gen++; _decode = decode; _want = []; _busy.Clear(); _bad.Clear(); } }

    public void Request(IEnumerable<string> files)
    {
        lock (_gate)
        {
            if (_stop) return;
            _want = [.. files.Where(f => !_busy.Contains(f) && !_bad.Contains(f))]; if (_want.Count == 0) return;
            if (_thread is null) { _thread = new(Work) { IsBackground = true, Name = "帧解码", Priority = ThreadPriority.BelowNormal }; _thread.Start(); }
            Monitor.Pulse(_gate);
        }
    }

    private void Work()
    {
        while (true)
        {
            string f; Func<string, T?> decode; int gen;
            lock (_gate)
            {
                while (_want.Count == 0 && !_stop) Monitor.Wait(_gate);
                if (_stop) return;
                f = _want[0]; _want.RemoveAt(0); _busy.Add(f); decode = _decode; gen = _gen;
            }
            T? img; try { img = decode(f); } catch { img = null; }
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
