using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
namespace KittyDesk.Tests;

/// <summary>
/// 完整素材包的合成替身：17 个动作、410 帧次、311 张 8 位调色板 PNG（PLTE + tRNS），面朝右，多个动作共用帧。
/// 画面只是色块，用来验证程序，不代表美术。真实素材不进仓库。
/// </summary>
public sealed class SyntheticPack : IDisposable
{
    public const int W = 896, H = 544;
    public string Dir { get; } = Directory.CreateTempSubdirectory("kitty-pack").FullName;
    private static readonly string[] Loops = ["idle", "sleep", "belly", "watch", "crouch", "carry"];
    private static readonly (string Id, int Frames, int Ms)[] Specs =
        [("idle", 29, 3380), ("blink", 17, 960), ("ear", 17, 880), ("tail", 29, 1850), ("lookUp", 27, 1600), ("petHead", 39, 2015), ("stretch", 33, 2150), ("paw", 19, 1160), ("sleep", 29, 4240),
         ("lieDown", 19, 1020), ("belly", 31, 3410), ("bellyRub", 43, 2240), ("rollBack", 19, 955), ("watch", 15, 1000), ("crouch", 11, 657), ("pounce", 18, 831), ("carry", 15, 2010)];

    public SyntheticPack()
    {
        object B(int x, int y, int w, int h) => new { x, y, w, h }; object P(int x, int y) => new { x, y };
        object head = B(554, 93, 212, 195), rear = B(163, 243, 205, 154), paw = B(657, 382, 119, 75), up = new { belly = B(244, 192, 273, 205), mouth = P(628, 318) };
        var zones = new Dictionary<string, object>
        {
            ["idle"] = new { head, rear, paw, mouth = P(662, 247) }, ["sleep"] = new { head = B(550, 118, 214, 195), paw }, ["lieDown"] = new { }, ["rollBack"] = new { }, ["belly"] = up, ["bellyRub"] = up,
            ["carry"] = new { head, rear, paw, mouth = P(662, 238) }, ["pounce"] = new { head = B(580, 127, 210, 182), paw = B(723, 370, 103, 87) }
        };
        var rest = new Dictionary<string, int[]> { ["idle"] = [520, 2050], ["belly"] = [370, 845], ["carry"] = [820, 2150] };
        var actions = new Dictionary<string, object>(); var files = new HashSet<string>();
        foreach (var (id, n, total) in Specs)
        {
            var loop = Loops.Contains(id); var frames = new List<object>();
            for (var i = 0; i < n; i++) { var f = FileOf(id, i, n, loop); files.Add(f); frames.Add(new { file = f, ms = At(i + 1) - At(i) }); }
            int At(int i) => (int)Math.Round((double)i * total / n, MidpointRounding.AwayFromZero);
            var a = new Dictionary<string, object> { ["loop"] = loop, ["frames"] = frames };
            if (zones.TryGetValue(id, out var z)) a["zones"] = z; if (rest.TryGetValue(id, out var r)) a["restMs"] = r;
            if (!loop) a["next"] = id is "lieDown" or "bellyRub" ? "belly" : "idle"; if (id == "pounce") a["contactFrame"] = 4;
            actions[id] = a;
        }
        var k = 0; foreach (var f in files) { var p = Path.Combine(Dir, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, IndexedPng(W, H, k++)); }
        File.WriteAllText(Path.Combine(Dir, "pet.json"), JsonSerializer.Serialize(new { name = "合成测试包", prototype = true, canvasWidth = W, canvasHeight = H, bodyHeight = 360, facing = "right", anchor = P(462, 448), actions }));
    }

    /// <summary>循环动作来回播；翻回来是侧躺倒放；首尾与相邻动作共用同一张图。</summary>
    private static string FileOf(string id, int i, int n, bool loop)
    {
        var edge = i == 0 || i == n - 1; var (k, j) = (id, loop ? Math.Min(i, n - 1 - i) : i);
        if (id == "rollBack") (k, j) = ("lieDown", n - 1 - i);
        if (id == "belly" && i == 20) j = 20;
        if (id is "belly" or "bellyRub" && edge) (k, j) = ("lieDown", 18);
        else if (id == "pounce" && i == n - 1) (k, j) = ("watch", 0);
        else if (k == "lieDown" && j == 0 || !loop && edge && id is not ("lieDown" or "rollBack" or "pounce")) (k, j) = ("idle", 0);
        return $"frames/{k}/{j:000}.png";
    }

    internal static void Chunk(Stream o, string t, byte[] d) { var b = new byte[12 + d.Length]; BinaryPrimitives.WriteInt32BigEndian(b, d.Length); System.Text.Encoding.ASCII.GetBytes(t, b.AsSpan(4)); d.CopyTo(b, 8); uint c = ~0u; foreach (var x in b.AsSpan(4, 4 + d.Length)) { c ^= x; for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; } BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8 + d.Length), ~c); o.Write(b); }
    public static byte[] IndexedPng(int w, int h, int seed, bool transparency = true)
    {
        var o = new MemoryStream(); o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ih = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(ih, w); BinaryPrimitives.WriteInt32BigEndian(ih.AsSpan(4), h); ih[8] = 8; ih[9] = 3; Chunk(o, "IHDR", ih);
        Chunk(o, "PLTE", [0, 0, 0, (byte)(40 + seed % 180), (byte)(90 + seed / 180 * 64), 89, 236, 151, 102]); if (transparency) Chunk(o, "tRNS", [0, 255, 170]);
        var raw = new byte[(w + 1) * h]; for (var y = h / 5; y < h * 4 / 5; y++) raw.AsSpan(y * (w + 1) + w / 7, w * 5 / 7).Fill((byte)(y % 9 == 0 ? 2 : 1));
        var z = new MemoryStream(); using (var s = new ZLibStream(z, CompressionLevel.Fastest, true)) s.Write(raw); Chunk(o, "IDAT", z.ToArray()); Chunk(o, "IEND", []); return o.ToArray();
    }
    public void Dispose() => Directory.Delete(Dir, true);
}

/// <summary>只在本机对自己的素材包跑：先把环境变量设为含 pet.json 的目录，没设置就跳过。</summary>
public class LocalPackFactAttribute : FactAttribute { public LocalPackFactAttribute(string variable) { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable))) Skip = "没有设置 " + variable; } }
/// <summary>KITTY_PACK 是完整 17 动作包，按正式包的标准检查。</summary>
public sealed class RealPackFactAttribute() : LocalPackFactAttribute("KITTY_PACK") { public static string? Path => Environment.GetEnvironmentVariable("KITTY_PACK"); }
