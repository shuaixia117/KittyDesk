using System.Text.Json;
namespace KittyDesk.Tests;

/// <summary>
/// 多视角包的合成替身：一个左右不对称的几何体，由同一个三维模型分别从四面算出，不是把一面镜像成另一面。
/// 左侧橙底竖条写 L，右侧蓝底圆点写 R，正面 F，背面 B；天线和手臂只在它自己的左边。字母若被镜像会直接反过来。
/// 四个方向的画布和锚点故意各不相同。摸头：背面没有；抬手（paw）：只有左侧有。每次在临时目录里生成。
/// </summary>
public class ViewPack : IDisposable
{
    public static readonly (string View, double Yaw, int W, int H, int Ax, int Ay)[] Cams = [("front", 0, 400, 480, 200, 430), ("right", 270, 576, 480, 300, 440), ("back", 180, 420, 500, 215, 455), ("left", 90, 576, 480, 262, 438)];
    public const int Body = 380; private const double Unit = 128, Pitch = 12 * Math.PI / 180;
    public string Dir { get; } private readonly bool _temp; private readonly double _s; private readonly int _aa;

    /// <param name="turns">带真实转身动画的方向对，例如 ("front","left") 表示从正面趴着转到左侧。</param>
    public ViewPack(double scale = .25, int idle = 6, int act = 5, string? dir = null, params (string From, string To)[] turns) : this(false, scale, idle, act, dir, turns) { }

    /// <param name="roam">再加上起身、站着转身（四个相邻方向来回）、走路、趴下。</param>
    protected internal ViewPack(bool roam, double scale, int idle, int act, string? dir, (string From, string To)[] turns)
    {
        Dir = dir ?? Directory.CreateTempSubdirectory("kitty-views").FullName; _temp = dir is null; _s = scale; _aa = scale >= 1 ? 2 : 1; Directory.CreateDirectory(Dir);
        var cams = roam ? Cams.Select(c => (c.View, c.Yaw, W: 640, H: 560, Ax: 320, Ay: 500)).ToArray() : Cams; // 转身时身子横过来，画布要装得下
        foreach (var c in cams)
        {
            var actions = new Dictionary<string, object> { ["idle"] = new { loop = true, frames = Frames(c, "idle", idle, 90, i => (c.Yaw, "idle", (double)i / idle)), zones = Zones(c) } };
            if (c.View != "back") actions["petHead"] = new { next = "idle", frames = Frames(c, "petHead", act, 80, i => (c.Yaw, "petHead", i / (act - 1.0))) };
            if (c.View == "left") actions["paw"] = new { next = "idle", frames = Frames(c, "paw", act, 80, i => (c.Yaw, "paw", i / (act - 1.0))) };
            var t = turns.Where(t => t.From == c.View).ToDictionary(t => t.To, t => { var d = Delta(c.Yaw, cams.First(x => x.View == t.To).Yaw); return (object)new { frames = Frames(c, "turn-" + t.To, act * 2, 50, i => (c.Yaw + d * (1 - Math.Cos(Math.PI * i / (act * 2 - 1.0))) / 2, "idle", 0)) }; });
            if (roam)
            {
                actions["rise"] = new { frames = Frames(c, "rise", act * 2, 50, i => (c.Yaw, "rise", i / (act * 2 - 1.0))) }; actions["settle"] = new { frames = Frames(c, "settle", act * 2, 50, i => (c.Yaw, "rise", 1 - i / (act * 2 - 1.0))) };
                if (c.View is "left" or "right") actions["walk"] = new { loop = true, stride = 4 * Step * Unit * _s, frames = Frames(c, "walk", act * 3, 60, i => (c.Yaw, "walk", i / (act * 3.0))) };
                foreach (var to in cams.Where(x => PetPack.Steps(c.View, x.View) == 1)) { var d = Delta(c.Yaw, to.Yaw); t[to.View] = new { standing = true, frames = Frames(c, "walk-turn-" + to.View, act * 3, 50, i => (c.Yaw + d * (1 - Math.Cos(Math.PI * i / (act * 3 - 1.0))) / 2, "stepTurn", i / (act * 3 - 1.0))) }; }
            }
            Write(c.View, new { name = c.View, prototype = true, canvasWidth = N(c.W), canvasHeight = N(c.H), bodyHeight = N(Body), facing = c.View == "right" ? "right" : "left", anchor = new { x = N(c.Ax), y = N(c.Ay) }, actions, turns = t });
        }
        Write("", new { name = "多视角几何体示例", prototype = true, defaultView = "front", views = Cams.ToDictionary(c => c.View, c => c.View) });
    }
    private static double Delta(double a, double b) { var d = b - a; return d > 180 ? d - 360 : d < -180 ? d + 360 : d; }
    /// <summary>走路时一只脚前后摆动的幅度（三维单位）。着地的半轮里身体前进两个幅度，一轮就是四个。</summary>
    private const double Step = .28;
    private int N(double v) => (int)Math.Round(v * _s);
    private void Write(string sub, object o) => File.WriteAllText(Path.Combine(Dir, sub, "pet.json"), JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

    private object[] Frames((string View, double Yaw, int W, int H, int Ax, int Ay) c, string id, int n, int ms, Func<int, (double Yaw, string Act, double T)> pose)
    {
        Directory.CreateDirectory(Path.Combine(Dir, c.View, id));
        Parallel.For(0, n, i => { var (y, a, t) = pose(i); File.WriteAllBytes(Path.Combine(Dir, c.View, id, $"{i:000}.png"), Render(c.W, c.H, c.Ax, c.Ay, y, a, t)); });
        return [.. Enumerable.Range(0, n).Select(i => (object)new { file = $"{id}/{i:000}.png", ms })];
    }

    // ---- 坐标：y 向上，它面朝 +z，自己的左边是 +x ----
    private record Part(bool Round, double X, double Y, double Z, double Hx, double Hy, double Hz, uint Color, bool Marked = false);
    private static List<Part> Parts(string act, double t)
    {
        double b = act == "idle" ? .03 * Math.Sin(2 * Math.PI * t) : 0, nod = act == "petHead" ? .22 * Math.Sin(Math.PI * t) : 0, up = act == "paw" ? Math.Sin(Math.PI * t) : 0;
        double lift = act switch { "rise" => .4 * t * t * (3 - 2 * t), "walk" or "stepTurn" => .4, _ => 0 }; if (act == "walk") b = .02 * Math.Sin(4 * Math.PI * t); nod -= lift;
        // 斜对角的两条腿同时着地。着地时匀速向后，抬起来再向前。
        Part Leg(double x, double z, double phase)
        {
            double dz = 0, up2 = 0, p = (t + phase) % 1; if (act == "walk") (dz, up2) = p < .5 ? (Step * (1 - 4 * p), 0) : (Step * (4 * p - 3), .12 * Math.Sin(2 * Math.PI * (p - .5))); else if (act == "stepTurn") up2 = .1 * Math.Max(0, Math.Sin(4 * Math.PI * (t + phase)));
            var h = (.4 + lift - up2) / 2; return new(false, x, h + up2, z + dz, .2, h, .22, 0x8C7B6B);
        }
        return [new(false, 0, 1.0 + lift, 0, .85, .62 + b, 1.35, 0xE8D9B0, true), new(true, .12, 1.95 + b * 2 - nod, 1.15, .55, .5, .55, 0xF3EEE2), new(true, .36, 2.05 + b * 2 - nod, 1.6, .13, .16, .13, 0x33302C), new(true, -.12, 2.05 + b * 2 - nod, 1.63, .08, .1, .1, 0x33302C),
            new(false, .4, 2.55 + b * 2 - nod, 1.1, .035, .28, .035, 0x6B6259), new(true, .4, 2.86 + b * 2 - nod, 1.1, .1, .1, .1, 0xD0453A), new(false, 0, 1.15 + b + lift, -1.62, .1, .1, .3, 0x5E8C61), new(true, 0, 1.3 + b + lift, -1.95, .2, .2, .2, 0x5E8C61),
            Leg(.55, .95, .25), Leg(-.55, .95, .75), Leg(.55, -.95, .75), Leg(-.55, -.95, .25), new(false, 1.0, .75 + lift + .75 * up, .8 + .35 * up, .14, .34, .16, 0xC98A3C)];
    }
    private static readonly Dictionary<char, string[]> Glyphs = new() { ['L'] = ["1....", "1....", "1....", "1....", "1....", "1....", "11111"], ['R'] = ["1111.", "1...1", "1...1", "1111.", "1.1..", "1..1.", "1...1"], ['F'] = ["11111", "1....", "1....", "1111.", "1....", "1....", "1...."], ['B'] = ["1111.", "1...1", "1...1", "1111.", "1...1", "1...1", "1111."] };
    /// <summary>机身的花纹。u 是从这一面正对着看时向右的方向，所以字母在自己那一面总是正的。</summary>
    private static uint Mark(char face, double u, double v)
    {
        double gx = (u + .1) / .11 + 2.5, gy = (.42 - v) / .11; if (gx is >= 0 and < 5 && gy is >= 0 and < 7 && Glyphs[face][(int)gy][(int)gx] == '1') return 0x2B2723;
        return face switch { 'L' => u is > .55 and < 1.2 && (int)((u - .55) / .13) % 2 == 0 ? 0xFFF4DCu : 0xE98B3A, 'R' => u is > .5 and < 1.2 && Math.Pow((u + 10) % .35 - .175, 2) + Math.Pow((v + 10) % .35 - .175, 2) < .012 ? 0xFFFFFFu : 0x4F86C6, 'F' => 0xE9C94B, _ => 0x9A8FB0 };
    }

    private byte[] Render(int cw, int ch, int ax, int ay, double yaw, string act, double t)
    {
        int w = N(cw), h = N(ch); var px = new byte[w * h * 4]; var parts = Parts(act, t); double a = yaw * Math.PI / 180, unit = Unit * _s, cp = Math.Cos(Pitch), sp = Math.Sin(Pitch), sy = Math.Sin(a), cy = Math.Cos(a);
        // 相机在 (sin a, 0, cos a) 方向略高处看过来；right 是画面向右，up 是画面向上。
        (double X, double Y, double Z) right = (cy, 0, -sy), up = (-sy * sp, cp, -cy * sp), dir = (-sy * cp, -sp, -cy * cp);
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++)
        {
            double r = 0, g = 0, b = 0; var hits = 0;
            for (var k = 0; k < _aa * _aa; k++)
            {
                double u = (x + (k % _aa + .5) / _aa - ax * _s) / unit, v = (ay * _s - (y + (k / _aa + .5) / _aa)) / unit;
                if (Trace(parts, (right.X * u + up.X * v - dir.X * 20, up.Y * v - dir.Y * 20, right.Z * u + up.Z * v - dir.Z * 20), dir) is not { } c) continue; hits++; r += c.R; g += c.G; b += c.B;
            }
            if (hits == 0) continue; var o = (y * w + x) * 4; px[o] = (byte)(r / hits); px[o + 1] = (byte)(g / hits); px[o + 2] = (byte)(b / hits); px[o + 3] = (byte)(255 * hits / (_aa * _aa));
        }
        return PrototypePack.RgbaPng(w, h, px);
    }

    private static (double R, double G, double B)? Trace(List<Part> parts, (double X, double Y, double Z) o, (double X, double Y, double Z) d)
    {
        var best = double.MaxValue; uint col = 0; (double X, double Y, double Z) n = default;
        foreach (var p in parts)
        {
            double ox = o.X - p.X, oy = o.Y - p.Y, oz = o.Z - p.Z, at; (double X, double Y, double Z) m;
            if (p.Round)
            {
                double ex = ox / p.Hx, ey = oy / p.Hy, ez = oz / p.Hz, fx = d.X / p.Hx, fy = d.Y / p.Hy, fz = d.Z / p.Hz, qa = fx * fx + fy * fy + fz * fz, qb = ex * fx + ey * fy + ez * fz, q = qb * qb - qa * (ex * ex + ey * ey + ez * ez - 1);
                if (q < 0) continue; at = (-qb - Math.Sqrt(q)) / qa; m = ((ox + d.X * at) / (p.Hx * p.Hx), (oy + d.Y * at) / (p.Hy * p.Hy), (oz + d.Z * at) / (p.Hz * p.Hz)); var l = Math.Sqrt(m.X * m.X + m.Y * m.Y + m.Z * m.Z); m = (m.X / l, m.Y / l, m.Z / l);
            }
            else
            {
                double In(double s, double v, double e) => Math.Abs(v) < 1e-9 ? Math.Abs(s) <= e ? -1e9 : 1e9 : (-Math.Sign(v) * e - s) / v; double Out(double s, double v, double e) => Math.Abs(v) < 1e-9 ? 1e9 : (Math.Sign(v) * e - s) / v;
                double ix = In(ox, d.X, p.Hx), iy = In(oy, d.Y, p.Hy), iz = In(oz, d.Z, p.Hz); at = Math.Max(ix, Math.Max(iy, iz)); if (at > Math.Min(Out(ox, d.X, p.Hx), Math.Min(Out(oy, d.Y, p.Hy), Out(oz, d.Z, p.Hz)))) continue;
                m = at == ix ? (-Math.Sign(d.X), 0, 0) : at == iy ? (0, -Math.Sign(d.Y), 0) : (0, 0, -Math.Sign(d.Z));
            }
            if (at >= best) continue; best = at; n = m; col = p.Color; if (!p.Marked || m.Y != 0) continue;
            double hx = ox + d.X * at, hy = oy + d.Y * at, hz = oz + d.Z * at; col = m.X > .5 ? Mark('L', -hz, hy) : m.X < -.5 ? Mark('R', hz, hy) : m.Z > .5 ? Mark('F', hx, hy) : Mark('B', -hx, hy);
        }
        if (best == double.MaxValue) return null; var lit = .72 + .28 * Math.Max(0, -(n.X * d.X + n.Y * d.Y + n.Z * d.Z) * .6 + n.Y * .4); return ((col >> 16 & 255) * lit, (col >> 8 & 255) * lit, (col & 255) * lit);
    }

    /// <summary>三维点投到这个方向的画布上。点击区和道具位置由它算出，和画面严格对应。</summary>
    private (double X, double Y) Project((string View, double Yaw, int W, int H, int Ax, int Ay) c, double x, double y, double z)
    { double a = c.Yaw * Math.PI / 180; return ((c.Ax + Unit * (x * Math.Cos(a) - z * Math.Sin(a))) * _s, (c.Ay - Unit * (y * Math.Cos(Pitch) - (x * Math.Sin(a) + z * Math.Cos(a)) * Math.Sin(Pitch))) * _s); }
    private Dictionary<string, object> Zones((string View, double Yaw, int W, int H, int Ax, int Ay) c)
    {
        object Around(double x, double y, double z, double r) { var (px, py) = Project(c, x, y, z); var k = r * Unit * _s; return new { x = px - k, y = py - k, w = k * 2, h = k * 2 }; }
        var o = new Dictionary<string, object> { ["head"] = Around(.12, 1.95, 1.15, .55), ["rear"] = Around(0, 1, -.6, .6) };
        if (c.View == "left") o["paw"] = Around(1.0, .7, .8, .38); if (c.View != "back") { var (x, y) = Project(c, .12, 1.7, 1.7); o["mouth"] = new { x, y }; } return o; // 背面看不到手和嘴
    }
    public void Dispose() { if (_temp) Directory.Delete(Dir, true); }
}
/// <summary>测试共用的小尺寸版本。</summary>
public sealed class SmallViewPack() : ViewPack(.25);
/// <summary>能自己起身、转身、走路的小尺寸版本。</summary>
public sealed class RoamPack() : ViewPack(true, .25, 4, 3, null, []);
