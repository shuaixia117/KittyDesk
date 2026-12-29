namespace KittyDesk.Core;

/// <summary>
/// 决定桌宠朝哪个方向。<see cref="Selected"/> 是用户选的，<see cref="Current"/> 是正在显示的。
/// 两者只在这些时候不同：动作还没播完、目标画面还没解码好，或者当前方向没有某个动作、临时借用别的方向。
/// 只在静息姿态时切换，之后总是回到 Selected，所以连着选几次，生效的是最后一次。不认识窗口和图片，便于测试。
/// 备好的图一直跟着它自己那次请求走，过期的请求晚到时连图一起丢掉，换不掉正在显示的画面。
/// </summary>
/// <param name="prepare">把某个方向的一张图先解码好，再回调；打不开时回调空。旧画面在这之前一直保留。</param>
/// <param name="adopt">换成这份清单和备好的图：最后一个参数负责让播放器开始播，窗口负责同时换掉画面和点击区。</param>
public sealed class ViewSwitcher<T>(PetPlayer player, Action<PetManifest, string, Action<T?>> prepare, Action<PetManifest, T, Action> adopt) where T : class
{
    /// <summary>这些小动作不值得为它们换方向。</summary>
    private static readonly string[] Minor = ["blink", "ear", "tail"];
    private PetPack _pack = new PetManifest(); private int _gen; private string? _target; private bool _borrowing, _adopting; private Queue<RoamStep>? _route; private RoamStep? _step; private bool _waiting; private Action? _arrive;

    public PetPack Pack => _pack;
    public string Selected { get; private set; } = "";
    public string Current { get; private set; } = "";
    public PetManifest Manifest => _pack.Views[Current];
    /// <summary>已经切到某个方向。第二个参数表示是否播了真实的转身动画；false 是直接切换。</summary>
    public event Action<string, bool>? Switched;
    /// <summary>自己活动结束，不论走完还是被打断。</summary>
    public event Action? Traveled;
    /// <summary>想切换的方向没有素材或打不开，保持现在的方向。</summary>
    public event Action<string>? Missing;

    /// <summary>换一套素材。原来选的方向还有就沿用。</summary>
    public void SetPack(PetPack pack, string? view) { _gen++; _target = null; _route = null; _waiting = false; _pack = pack; Selected = Current = view is not null && pack.Views.ContainsKey(view) ? view : pack.Default; }

    public bool Select(string view)
    {
        if (!_pack.Views.ContainsKey(view)) { Missing?.Invoke(view); return false; }
        Abort(); Selected = view; player.Settle(); Pump(); return true;
    }

    /// <summary>能换就换到 Selected。播放器每次有变化后调用，重复调用没有副作用。</summary>
    public void Pump()
    {
        if (!_adopting && _route is not null && !_waiting && !player.Touring) { _route = null; _gen++; Traveled?.Invoke(); } // 走到一半被别的动作打断
        if (_adopting || !player.AtRest || _target is not null && (_borrowing || _target == Selected)) return;
        if (Selected == Current) { if (_target is not null) { _gen++; _target = null; } return; }
        Go(Selected, player.First, null);
    }

    /// <summary>有没有哪个方向能做这个动作。</summary>
    public bool Can(string action) => _pack.Views.Values.Any(m => m.Has(action));

    /// <summary>
    /// 当前方向做不了、别的方向能做时，先过去再执行 then。相邻方向优先。素材接得上就起身、转身、趴下，走到一半被叫停就算了；接不上才直接换过去，做完再换回来。返回 false 表示不需要或现在不能借用，由调用方按当前方向处理。
    /// </summary>
    /// <param name="action">找哪个动作，决定去哪个方向。</param>
    /// <param name="first">then 执行后最先显示的图。未必是 action 的首帧，例如露肚子要先侧躺。</param>
    public bool Borrow(string action, Func<PetManifest, string> first, Action then)
    {
        if (_adopting || Manifest.Has(action) || Minor.Contains(action) || !player.CanLeave) return false;
        if (Nearest(action) is not { } to) return false; if (WayTo(action) is { } way && Travel(way)) _arrive = then; else Go(to, first, then); return true;
    }
    /// <summary>去最近的、有这个动作的方向，走得到才去，到了就留在那边。用于睡觉这类要一直保持的姿势。</summary>
    public bool Seek(string action) => WayTo(action) is { } way && Travel(way);
    /// <summary>在这个方向就能做，或者走得到能做的方向。</summary>
    public bool Reaches(string action) => Manifest.Has(action) || WayTo(action) is not null;
    private string? Nearest(string action) => PetPack.Directions.Where(d => d != Current && _pack.Views.TryGetValue(d, out var m) && m.Has(action)).OrderBy(d => PetPack.Steps(Current, d)).FirstOrDefault();
    private List<RoamStep>? WayTo(string action) => !Manifest.Has(action) && Nearest(action) is { } to ? Roam.Route(_pack, Current, to) : null;

    // ---- 自己活动 ----
    public bool Traveling => _route is not null && (_waiting || player.Touring);
    /// <summary>按 <see cref="Roam.Route"/> 给的步骤一段段播，停在哪个方向，哪个方向就成为现在的选择。</summary>
    /// <param name="ready">出发前还要做的准备，做好了再调用传给它的方法。等的时候她照常趴着，这时叫停就不去了。</param>
    public bool Travel(IReadOnlyList<RoamStep> steps, Action<Action>? ready = null)
    {
        if (_adopting || _target is not null || !player.CanLeave || player.Reduced || steps.Count == 0 || steps[0].View != Current) return false;
        _route = new(steps); _step = null; _arrive = null; if (ready is null) { Step(); return true; }
        _waiting = true; var id = ++_gen; ready(() => { if (id != _gen || !_waiting) return; if (!player.CanLeave) { Abort(); return; } _waiting = false; Step(); }); return true;
    }

    /// <summary>这一趟接下来要播的各段，按先后排列，供提前解码，包括转身之后的方向。</summary>
    public IEnumerable<(PetManifest View, PetAction Clip)> Ahead => _route is null ? [] : _route.Select(s => (_pack.Views[s.View], Clip(_pack.Views[s.View], s.Clip)));

    /// <summary>
    /// 别走了。走着的时候按步态相位接进收步，停稳再趴下；正在起身或转身，做完这一段再去最近能趴下的地方。
    /// 素材没有收步时只能就地趴下。
    /// </summary>
    public void Halt()
    {
        _arrive = null; if (_waiting) { Abort(); return; } if (!Traveling || _step is not { } s || s.Clip == Roam.Settle) return; var (view, up) = After(s); var down = up ? Roam.Down(_pack, view, view == s.View ? null : s.View) : []; if (down is null) return;
        if (s.Clip is Roam.Start or Roam.Walk && Manifest.Has(Roam.Stop))
        {
            var enter = Manifest.Actions[Roam.Stop].Enter?.GetValueOrDefault(s.Clip); _route = new([new(view, Roam.Stop), .. down]);
            player.Leave(i => i < enter?.Length && enter[i] is { } to ? () => { _route = new([new(view, Roam.Stop, 1, to), .. down]); Step(); } : null); return;
        }
        _route = new(down); if (s.Clip == Roam.Walk) Step(false);
    }

    /// <summary>立刻回到趴着，用于隐藏、换素材这类不需要过渡的时候。</summary>
    public void Abort() { if (_route is null) return; var on = !_waiting && player.Touring; _route = null; _waiting = false; _gen++; if (on) player.Rest(); Traveled?.Invoke(); }

    private static string? Toward(RoamStep s) => s.Clip.StartsWith(PetPlayer.TurnPrefix) ? s.Clip[PetPlayer.TurnPrefix.Length..] : null;
    private (string View, bool Up) After(RoamStep s) => Toward(s) is { } to ? (to, _pack.Views[s.View].Turns[to].Standing) : (s.View, s.Clip != Roam.Settle);

    private void Step() => Step(_step is not null && player.Touring);
    private void Step(bool joined)
    {
        if (_route is null) return; var end = _step is { } last && player.Touring ? After(last).View : Current; var next = _route.TryDequeue(out var n) ? n : null; var view = next?.View ?? end;
        if (joined && next is { Entry: 0 } && _step is { } turn && Toward(turn) is { } via && Toward(next) is { } to && _pack.Repeats(turn.View, via, to)) next = next with { Entry = 1 }; // 连着转，中间那张站姿只显示一次
        _step = next;
        void Done() { var then = _arrive; _arrive = null; Traveled?.Invoke(); if (player.AtRest && !Traveling) then?.Invoke(); }
        void Play() { if (next is not null) { player.Tour(next.Clip, next.Loops, Step, next.Entry, joined); return; } _route = null; player.Rest(); }
        if (view == Current) { Selected = Current; Play(); if (next is null) Done(); return; }
        // 转完身了：备好新方向的图再换，等的时候停在转身的最后一帧。
        var id = ++_gen; var m = _pack.Views[view]; var file = next is null ? player.First(m) : Clip(m, next.Clip).Frames[next.Entry].File;
        prepare(m, file, pic =>
        {
            if (id != _gen) return; if (pic is null) { Abort(); Missing?.Invoke(view); return; }
            Current = Selected = view; _adopting = true; try { adopt(m, pic, () => { player.SetManifest(m); Play(); }); } finally { _adopting = false; }
            Switched?.Invoke(view, true); if (next is null) Done();
        });
    }
    private static PetAction Clip(PetManifest m, string clip) => clip.StartsWith(PetPlayer.TurnPrefix) ? m.Turns[clip[PetPlayer.TurnPrefix.Length..]] : m.Actions[clip];

    private void Go(string view, Func<PetManifest, string> first, Action? then)
    {
        var id = ++_gen; _target = view; _borrowing = then is not null; var m = _pack.Views[view]; var file = first(m);
        prepare(m, file, pic =>
        {
            if (id != _gen) return; _target = null;
            if (pic is null) { if (then is null) { Selected = Current; Missing?.Invoke(view); } return; }
            if (!(then is null ? player.AtRest : player.CanLeave)) return; // 准备期间开始了别的动作：换方向等它播完再来，借用就算了
            if (first(m) != file) { Go(view, first, then); return; } // 准备期间开关了专注或减少动态，要先显示的已经不是这张
            if (!player.Turn(view, () => Arrive(view, pic, true, then))) Arrive(view, pic, false, then);
        });
    }

    private void Arrive(string view, T pic, bool turned, Action? then)
    {
        Current = view; var m = Manifest; _adopting = true;
        try { adopt(m, pic, () => { player.SetManifest(m); then?.Invoke(); }); } finally { _adopting = false; }
        Switched?.Invoke(view, turned);
    }
}
