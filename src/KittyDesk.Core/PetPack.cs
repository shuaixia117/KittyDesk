namespace KittyDesk.Core;

/// <summary>
/// 一套素材。普通包只有一份清单。多视角包的 pet.json 只写索引（views），每个方向是一个文件夹，里面各是一套完整的普通包，
/// 有自己的画布、锚点、点击区和道具位置，也能单独导入。方向与动作互不相干：某个方向少几个动作是正常情况。
/// </summary>
public sealed class PetPack
{
    /// <summary>转一圈的顺序，前后两项（首尾相接）才是相邻方向。left / right 指猫面朝画面的左侧或右侧，看到的正好是它自己的左侧或右侧。</summary>
    public static readonly string[] Directions = ["front", "right", "back", "left"];
    public static string NameOf(string d) => d switch { "front" => "正面", "back" => "背面", "left" => "左侧", "right" => "右侧", _ => d };
    /// <summary>两个方向隔几步，0 到 2。不认识的方向为空。</summary>
    public static int? Steps(string a, string b) { int i = Array.IndexOf(Directions, a), j = Array.IndexOf(Directions, b), n = Math.Abs(i - j); return i < 0 || j < 0 ? null : Math.Min(n, 4 - n); }

    private readonly PetManifest _root; private readonly Dictionary<string, PetManifest> _views = []; private readonly List<string> _err = [], _off = [];
    public string Dir => _root.Dir;
    public string Name => _root.Name;
    public bool Prototype => _root.Prototype || _views.Values.Any(v => v.Prototype);
    public bool Multi => _root.Views is not null;
    /// <summary>能用的方向和各自的清单。普通包只有一项，键为空字符串。</summary>
    public IReadOnlyDictionary<string, PetManifest> Views => _views;
    /// <summary>第一次显示时的方向。</summary>
    public string Default => _root.DefaultView is { } d && _views.ContainsKey(d) ? d : new[] { "front", "left", "right", "back", "" }.FirstOrDefault(_views.ContainsKey) ?? "";
    /// <summary>跳过、停用的记录，写进日志用。</summary>
    public List<string> Log { get; } = [];

    private PetPack(PetManifest root) => _root = root;
    public static implicit operator PetPack(PetManifest m) { var p = new PetPack(m); p._views[""] = m; return p; }

    public static PetPack Load(string dir)
    {
        var root = PetManifest.Load(dir); if (root.Views is not { } views) return root; var p = new PetPack(root);
        foreach (var (d, folder) in views)
        {
            if (!Directions.Contains(d)) { p._off.Add($"{d}：不认识的方向，不会被用到。方向只有 {string.Join("、", Directions)}。"); continue; }
            string at; try { at = Path.GetFullPath(Path.Combine(root.Dir, folder ?? "")); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { p._err.Add($"{d}：文件夹名无效。"); continue; }
            if (!at.StartsWith(root.Dir + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { p._err.Add($"{d}：“{folder}”应是素材目录里的一个文件夹。"); continue; }
            if (!File.Exists(Path.Combine(at, "pet.json"))) { p._off.Add($"{d}：找不到 {folder}/pet.json，这个方向已停用。"); continue; }
            try { var m = PetManifest.Load(at); if (m.Views is not null) p._err.Add($"{d}：方向里不能再写 views。"); else p._views[d] = m; }
            catch (Exception e) when (e is FormatException or System.Text.Json.JsonException) { p._err.Add($"{d}：{PetImport.Explain(e)}"); }
        }
        return p;
    }

    /// <summary>同 <see cref="PetManifest.Validate"/>。多视角包里每个方向分别检查；只有所有方向都没有的动作才提醒缺少。</summary>
    public (List<string> Errors, List<string> Warnings) Validate()
    {
        Log.Clear(); if (!Multi) { var r = _root.Validate(); Log.AddRange(_root.Log); return r; }
        List<string> err = [.. _err], warn = []; Log.AddRange(_off.Select(o => "停用 " + o));
        if (_root.Actions.Count > 0) err.Add("写了 views 时，动作放在各方向的 pet.json 里，最外层不要写 actions。");
        foreach (var (d, m) in _views)
        {
            var (e, w) = m.Validate(partial: true); err.AddRange(e.Select(x => $"{d} · {x}")); warn.AddRange(w.Select(x => $"{d} · {x}")); Log.AddRange(m.Log.Select(x => $"{d} · {x}"));
            if (d is "left" or "right" && m.Facing != d) err.Add($"{d}：清单里写的是 facing={m.Facing}，左右不一致。请确认没有放反，也不要用镜像图顶替。");
            foreach (var t in m.Turns.Keys) if (Steps(d, t) != 1) warn.Add($"{d} · turns.{t}：只支持转向相邻方向，不会被用到。");
        }
        if (_views.Count == 0) err.Add("没有一个方向能用。");
        if (_root.DefaultView is { } v && v != Default) warn.Add($"defaultView：没有“{v}”这个方向，改用 {Default}。");
        warn.InsertRange(0, _off); if (_views.Count == 0) return (err, warn);
        if (!_views.Values.Any(m => m.Actions.TryGetValue("idle", out var i) && i.Zones?.Head is { W: > 0, H: > 0 })) warn.Add("所有方向的 idle 都没有头部点击区（zones.head），点头不会有反应。");
        foreach (var k in PetManifest.KnownActions) if (!_views.Values.Any(m => m.Has(k) || m.Actions.TryGetValue(k, out var a) && a.Disabled is not null)) warn.Add($"{k}：还没有素材，暂时不会出现。");
        return (err, warn);
    }

    private readonly Dictionary<(string, string, string), bool> _repeats = [];
    /// <summary>
    /// 从 from 转到 via、接着转到 to 时，前一段的最后一张和后一段的第一张是不是同一张图。是的话只显示一次，否则经过中间那个方向时会顿一下。
    /// </summary>
    public bool Repeats(string from, string via, string to)
    {
        if (_repeats.TryGetValue((from, via, to), out var same)) return same;
        if (_views.TryGetValue(from, out var a) && _views.TryGetValue(via, out var b) && a.Turns.TryGetValue(via, out var x) && b.Turns.TryGetValue(to, out var y) && x.Frames.Count > 0 && y.Frames.Count > 1)
            try { FileInfo p = new(Path.Combine(a.Dir, x.Frames[^1].File)), q = new(Path.Combine(b.Dir, y.Frames[0].File)); same = p.Length == q.Length && File.ReadAllBytes(p.FullName).AsSpan().SequenceEqual(File.ReadAllBytes(q.FullName)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return _repeats[(from, via, to)] = same;
    }

    /// <summary>启动时去掉不能用的方向，其余照常。</summary>
    internal void Drop(string view, string why) { _views.Remove(view); Log.Add($"停用 {view}：{why}"); }
}

/// <summary>
/// 窗口的大小和脚底位置，单位是逻辑像素。多个方向把各自的脚底锚点对齐到同一点，取能容下所有方向的范围：
/// 切换方向时窗口不用移动，脚底自然不动。普通包就是整张画布。
/// </summary>
public sealed class Stage
{
    private readonly double _height;
    public double Width { get; } public double Height { get; } public Foot Foot { get; }
    private double FootX => Foot.X * Width; private double FootY => Foot.Y * Height;

    public Stage(IReadOnlyCollection<PetManifest> views, double petHeight)
    {
        _height = petHeight; double l = 0, u = 0, r = 0, d = 0;
        foreach (var m in views)
        {
            var (w, h) = Size(m); l = Math.Max(l, m.Foot.X * w); r = Math.Max(r, w - m.Foot.X * w); u = Math.Max(u, m.Foot.Y * h); d = Math.Max(d, h - m.Foot.Y * h);
            (Width, Height, Foot) = (w, h, m.Foot);
        }
        if (views.Count > 1) (Width, Height, Foot) = (l + r, u + d, new(l / (l + r), u / (u + d)));
    }

    public (double W, double H) Size(PetManifest m) { var k = _height / m.BodyHeight; return (m.CanvasWidth * k, m.CanvasHeight * k); }
    /// <summary>这个方向的画布左上角在窗口里的位置。</summary>
    public (double X, double Y) Offset(PetManifest m) { var (w, h) = Size(m); return (Math.Max(0, FootX - m.Foot.X * w), Math.Max(0, FootY - m.Foot.Y * h)); }
}
