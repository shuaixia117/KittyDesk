namespace KittyDesk.Core;

/// <summary>组会、截图、手动隐藏三种原因互相独立，截图结束后自然回到之前的状态。</summary>
public sealed class SurfaceState
{
    public bool UserHidden { get; set; }
    public bool Meeting { get; set; }
    public bool Capturing { get; set; }
    public bool Locked { get; set; }
    public bool PetVisible => !UserHidden && !Meeting && !Capturing;
    public bool CanNotify => !Meeting && !Capturing && !Locked;
}

public readonly record struct PxRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
    public long Overlap(PxRect o)
    {
        long w = Math.Min(Right, o.Right) - Math.Max(X, o.X), h = Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

public sealed record MonitorInfo(string Id, PxRect Bounds, PxRect Work, double Scale, bool Primary);

public sealed class PetPlacement
{
    public string Monitor { get; set; } = "";
    /// <summary>相对显示器左上角的物理像素。</summary>
    public int Dx { get; set; }
    public int Dy { get; set; }
    /// <summary>脚底踩在工作区底边上。任务栏高度或缩放变了也继续踩着。旧版没有这一项，为空。</summary>
    public bool? Grounded { get; set; }
}

/// <summary>全部用物理像素，允许负坐标。</summary>
public static class ScreenMath
{
    /// <summary>选区从冻结图所在窗口的逻辑坐标换算成位图像素，不依赖缩放数值，混合缩放下也对得上。</summary>
    public static PxRect SelectionToPixels(double x1, double y1, double x2, double y2, double viewW, double viewH, int bmpW, int bmpH)
    {
        if (viewW <= 0 || viewH <= 0) return default;
        double sx = bmpW / viewW, sy = bmpH / viewH;
        int l = (int)Math.Round(Math.Clamp(Math.Min(x1, x2) * sx, 0, bmpW)), r = (int)Math.Round(Math.Clamp(Math.Max(x1, x2) * sx, 0, bmpW));
        int t = (int)Math.Round(Math.Clamp(Math.Min(y1, y2) * sy, 0, bmpH)), b = (int)Math.Round(Math.Clamp(Math.Max(y1, y2) * sy, 0, bmpH));
        return new(l, t, r - l, b - t);
    }

    public static MonitorInfo? MonitorOf(PxRect w, IReadOnlyList<MonitorInfo> ms)
    {
        if (ms.Count == 0) return null;
        var best = ms.MaxBy(m => m.Bounds.Overlap(w))!;
        if (best.Bounds.Overlap(w) > 0) return best;
        long cx = w.X + w.W / 2, cy = w.Y + w.H / 2;
        return ms.MinBy(m => { long dx = Math.Max(0, Math.Max(m.Bounds.X - cx, cx - m.Bounds.Right)), dy = Math.Max(0, Math.Max(m.Bounds.Y - cy, cy - m.Bounds.Bottom)); return dx * dx + dy * dy; });
    }

    public static PxRect Clamp(PxRect w, PxRect area) => w with
    {
        X = Math.Max(area.X, Math.Min(w.X, area.Right - w.W)),
        Y = Math.Max(area.Y, Math.Min(w.Y, area.Bottom - w.H))
    };

    public static PxRect Snap(PxRect w, PxRect area, int dist)
    {
        if (Math.Abs(w.X - area.X) <= dist) w = w with { X = area.X };
        else if (Math.Abs(w.Right - area.Right) <= dist) w = w with { X = area.Right - w.W };
        if (Math.Abs(w.Y - area.Y) <= dist) w = w with { Y = area.Y };
        else if (Math.Abs(w.Bottom - area.Bottom) <= dist) w = w with { Y = area.Bottom - w.H };
        return w;
    }

    // ---- 猫的位置以脚底锚点为准。锚点以下是画布留白和垂下的尾毛，允许伸到任务栏后面 ----
    private static PxRect Standing(PxRect w, Foot f) => w with { H = Math.Clamp((int)Math.Round(w.H * f.Y), 1, Math.Max(1, w.H)) };
    private static PxRect Keep(PxRect w, PxRect area, Foot f) => Clamp(Standing(w, f), area) with { H = w.H };
    private static PxRect Ground(PxRect w, PxRect area, Foot f) => w with { Y = area.Bottom - Standing(w, f).H };
    private static bool OnGround(PxRect w, PxRect area, Foot f) => Math.Abs(Standing(w, f).Bottom - area.Bottom) <= 2;

    /// <summary>拖动结束：靠近边缘时贴上去，脚底不低于工作区底边。</summary>
    public static PxRect Settle(PxRect w, MonitorInfo m, Foot f) => Keep(Snap(Standing(w, f), m.Work, (int)(16 * m.Scale)) with { H = w.H }, m.Work, f);

    /// <summary>改变大小或换素材：脚底锚点留在原处。原本踩着底边的继续踩着，多次缩放也不会积累误差。</summary>
    public static PxRect KeepFoot(PxRect old, Foot from, int w, int h, Foot to, MonitorInfo m)
    {
        var r = new PxRect((int)Math.Round(old.X + old.W * from.X - w * to.X), (int)Math.Round(old.Y + old.H * from.Y - h * to.Y), w, h);
        return Keep(OnGround(old, m.Work, from) ? Ground(r, m.Work, to) : r, m.Work, to);
    }

    public static PetPlacement Remember(PxRect w, IReadOnlyList<MonitorInfo> ms, Foot f) =>
        MonitorOf(w, ms) is { } m ? new() { Monitor = m.Id, Dx = w.X - m.Bounds.X, Dy = w.Y - m.Bounds.Y, Grounded = OnGround(w, m.Work, f) } : new();

    /// <summary>还原位置；那块屏幕不在了就回到主屏右下角，绝不留在看不见的地方。</summary>
    public static PxRect Restore(PetPlacement? p, int w, int h, IReadOnlyList<MonitorInfo> ms, Foot f)
    {
        if (p is not null && ms.FirstOrDefault(x => x.Id == p.Monitor) is { } m)
        {
            var r = new PxRect(m.Bounds.X + p.Dx, m.Bounds.Y + p.Dy, w, h);
            return Keep(p.Grounded ?? Math.Abs(r.Bottom - m.Work.Bottom) <= 2 ? Ground(r, m.Work, f) : r, m.Work, f); // 旧版按窗口底边贴着任务栏
        }
        var pm = ms.FirstOrDefault(x => x.Primary) ?? ms[0];
        return Ground(new(pm.Work.Right - w - (int)(24 * pm.Scale), 0, w, h), pm.Work, f);
    }

    /// <summary>把卡片放在锚点附近：优先右下，放不下就翻到另一侧。</summary>
    public static PxRect PlaceNear(PxRect anchor, int w, int h, PxRect area, int gap)
    {
        var x = anchor.Right + gap + w <= area.Right ? anchor.Right + gap : anchor.X - gap - w;
        var y = anchor.Bottom + gap + h <= area.Bottom ? anchor.Bottom + gap : anchor.Y - gap - h;
        return Clamp(new(x, y, w, h), area);
    }

    /// <summary>窗口不出工作区，并让开猫：取遮挡最少、挪动最小的位置。</summary>
    public static PxRect Aside(PxRect w, PxRect pet, PxRect area)
    {
        w = Clamp(w, area);
        return new[] { w, w with { X = pet.X - w.W }, w with { X = pet.Right }, w with { Y = pet.Y - w.H }, w with { Y = pet.Bottom } }
            .Select(r => Clamp(r, area)).MinBy(r => (r.Overlap(pet), Math.Abs(r.X - w.X) + Math.Abs(r.Y - w.Y)));
    }

    /// <summary>气泡在猫头顶居中，顶不下就放到身侧。</summary>
    public static PxRect PlaceAbove(PxRect pet, int w, int h, PxRect area, int gap)
    {
        if (pet.Y - gap - h >= area.Y) return Clamp(new(pet.X + (pet.W - w) / 2, pet.Y - gap - h, w, h), area);
        var x = pet.X - gap - w >= area.X ? pet.X - gap - w : pet.Right + gap;
        return Clamp(new(x, pet.Y, w, h), area);
    }
}

public readonly record struct Hotkey(bool Ctrl, bool Alt, bool Shift, bool Win, string Key)
{
    public uint Modifiers => (Alt ? 1u : 0) | (Ctrl ? 2u : 0) | (Shift ? 4u : 0) | (Win ? 8u : 0);
    public uint VirtualKey => Key.Length == 1 ? Key[0]
        : Key[0] == 'F' && int.TryParse(Key.AsSpan(1), out var n) ? (uint)(0x6F + n) : 0;

    public static bool TryParse(string? s, out Hotkey h)
    {
        h = default;
        bool c = false, a = false, sh = false, w = false; string? key = null;
        foreach (var raw in (s ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": c = true; break;
                case "alt": a = true; break;
                case "shift": sh = true; break;
                case "win": w = true; break;
                default:
                    var k = raw.ToUpperInvariant();
                    var ok = k.Length == 1 && (k[0] is >= 'A' and <= 'Z' or >= '0' and <= '9')
                             || k.Length is 2 or 3 && k[0] == 'F' && int.TryParse(k.AsSpan(1), out var n) && n is >= 1 and <= 24;
                    if (!ok || key is not null) return false;
                    key = k; break;
            }
        }
        // 至少要有 Ctrl / Alt / Win，否则会吞掉平常打字。
        if (key is null || !(c || a || w)) return false;
        h = new(c, a, sh, w, key);
        return true;
    }

    public override string ToString() => string.Join('+', new[] { Ctrl ? "Ctrl" : null, Alt ? "Alt" : null, Shift ? "Shift" : null, Win ? "Win" : null, Key }.Where(x => x is not null));
}
