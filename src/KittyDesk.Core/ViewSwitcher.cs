namespace KittyDesk.Core;

/// <summary>
/// 决定桌宠朝哪个方向。<see cref="Selected"/> 是用户选的，<see cref="Current"/> 是正在显示的。
/// 两者只在这些时候不同：动作还没播完、目标画面还没解码好，或者当前方向没有某个动作、临时借用别的方向。
/// 只在静息姿态时切换，之后总是回到 Selected，所以连着选几次，生效的是最后一次。不认识窗口和图片，便于测试。
/// </summary>
/// <param name="prepare">把某个方向的一张图先解码好，再回调；打不开时回调 false。旧画面在这之前一直保留。</param>
/// <param name="adopt">换成这份清单：start 负责让播放器开始播，窗口负责同时换掉画面和点击区。</param>
public sealed class ViewSwitcher(PetPlayer player, Action<PetManifest, string, Action<bool>> prepare, Action<PetManifest, Action> adopt)
{
    /// <summary>这些小动作不值得为它们换方向。</summary>
    private static readonly string[] Minor = ["blink", "ear", "tail"];
    private PetPack _pack = new PetManifest(); private int _gen; private string? _target; private bool _borrowing, _adopting;

    public PetPack Pack => _pack;
    public string Selected { get; private set; } = "";
    public string Current { get; private set; } = "";
    public PetManifest Manifest => _pack.Views[Current];
    /// <summary>已经切到某个方向。第二个参数表示是否播了真实的转身动画；false 是直接切换。</summary>
    public event Action<string, bool>? Switched;
    /// <summary>想切换的方向没有素材或打不开，保持现在的方向。</summary>
    public event Action<string>? Missing;

    /// <summary>换一套素材。原来选的方向还有就沿用。</summary>
    public void SetPack(PetPack pack, string? view) { _gen++; _target = null; _pack = pack; Selected = Current = view is not null && pack.Views.ContainsKey(view) ? view : pack.Default; }

    public bool Select(string view)
    {
        if (!_pack.Views.ContainsKey(view)) { Missing?.Invoke(view); return false; }
        Selected = view; player.Settle(); Pump(); return true;
    }

    /// <summary>能换就换到 Selected。播放器每次有变化后调用，重复调用没有副作用。</summary>
    public void Pump()
    {
        if (_adopting || !player.AtRest || _target is not null && (_borrowing || _target == Selected)) return;
        if (Selected == Current) { if (_target is not null) { _gen++; _target = null; } return; }
        Go(Selected, null, false, null);
    }

    /// <summary>有没有哪个方向能做这个动作。</summary>
    public bool Can(string action) => _pack.Views.Values.Any(m => m.Has(action));

    /// <summary>当前方向做不了、别的方向能做时，先切过去再执行 then。相邻方向优先。返回 false 表示不需要或现在不能借用，由调用方按当前方向处理。</summary>
    public bool Borrow(string action, bool sustain, Action then)
    {
        if (_adopting || Manifest.Has(action) || Minor.Contains(action) || !player.AtRest) return false;
        var to = PetPack.Directions.Where(d => d != Current && _pack.Views.TryGetValue(d, out var m) && m.Has(action)).OrderBy(d => PetPack.Steps(Current, d)).FirstOrDefault();
        if (to is null) return false; Go(to, action, sustain, then); return true;
    }

    private void Go(string view, string? action, bool sustain, Action? then)
    {
        var id = ++_gen; _target = view; _borrowing = then is not null; var m = _pack.Views[view];
        prepare(m, player.First(m, action, sustain), ok =>
        {
            if (id != _gen) return; _target = null;
            if (!ok) { if (then is null) { Selected = Current; Missing?.Invoke(view); } return; }
            if (!player.AtRest) return; // 准备期间开始了别的动作，等它播完再说
            if (!player.Turn(view, () => Arrive(view, true, then))) Arrive(view, false, then);
        });
    }

    private void Arrive(string view, bool turned, Action? then)
    {
        Current = view; var m = Manifest; _adopting = true;
        try { adopt(m, () => { player.SetManifest(m); then?.Invoke(); }); } finally { _adopting = false; }
        Switched?.Invoke(view, turned);
    }
}
