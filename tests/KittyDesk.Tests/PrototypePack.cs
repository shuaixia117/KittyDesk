using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
namespace KittyDesk.Tests;

/// <summary>
/// 四动作原型包的合成替身：576×480 的 RGBA 图，面朝左，只有待机、摸头、抬爪、伸懒腰，帧长在 62 和 63 毫秒之间交替。
/// 没有别的动作，也没有嘴部坐标。画面是色块，每次在临时目录里生成。
/// </summary>
public sealed class PrototypePack : IDisposable
{
    public const int W = 576, H = 480;
    public static readonly (string Id, int Frames)[] Specs = [("idle", 96), ("petHead", 48), ("paw", 40), ("stretch", 56)];
    public string Dir { get; } = Directory.CreateTempSubdirectory("kitty-proto").FullName;

    public PrototypePack()
    {
        var actions = new Dictionary<string, object>(); var seed = 0;
        foreach (var (id, n) in Specs)
        {
            Directory.CreateDirectory(Path.Combine(Dir, id)); for (var i = 0; i < n; i++) File.WriteAllBytes(Path.Combine(Dir, id, $"{i:000}.png"), Frame(seed++));
            var a = new Dictionary<string, object> { ["loop"] = id == "idle", ["frames"] = Enumerable.Range(0, n).Select(i => new { file = $"{id}/{i:000}.png", ms = 62 + i % 2 }) };
            if (id == "idle") a["zones"] = new { head = new { x = 70, y = 60, w = 190, h = 170 }, paw = new { x = 120, y = 370, w = 130, h = 70 }, rear = new { x = 330, y = 200, w = 180, h = 220 } }; else a["next"] = "idle";
            actions[id] = a;
        }
        File.WriteAllText(Path.Combine(Dir, "pet.json"), JsonSerializer.Serialize(new { name = "四动作合成原型", prototype = true, canvasWidth = W, canvasHeight = H, bodyHeight = 403, facing = "left", anchor = new { x = 257, y = 438 }, actions }));
    }

    private static byte[] Frame(int seed)
    {
        var px = new byte[W * H * 4];
        for (var y = 40; y < 438; y++) for (var x = 60; x < 520; x++) { var o = (y * W + x) * 4; px[o] = (byte)(60 + seed % 160); px[o + 1] = (byte)(y / 2); px[o + 2] = 90; px[o + 3] = (byte)(x < 64 ? 120 : 255); }
        return RgbaPng(W, H, px);
    }

    public static byte[] RgbaPng(int w, int h, ReadOnlySpan<byte> px)
    {
        var o = new MemoryStream(); o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ih = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(ih, w); BinaryPrimitives.WriteInt32BigEndian(ih.AsSpan(4), h); ih[8] = 8; ih[9] = 6; SyntheticPack.Chunk(o, "IHDR", ih);
        var z = new MemoryStream(); using (var s = new ZLibStream(z, CompressionLevel.Fastest, true)) for (var y = 0; y < h; y++) { s.WriteByte(0); s.Write(px.Slice(y * w * 4, w * 4)); }
        SyntheticPack.Chunk(o, "IDAT", z.ToArray()); SyntheticPack.Chunk(o, "IEND", []); return o.ToArray();
    }
    /// <summary>读回 <see cref="RgbaPng"/> 写出的图（每行都没有滤波），只用于核对测试图。</summary>
    public static (int W, int H, byte[] Px) ReadRgba(string file)
    {
        var b = File.ReadAllBytes(file); int w = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16)), h = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20)), n = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(33)); var px = new byte[w * h * 4];
        using var z = new ZLibStream(new MemoryStream(b, 41, n), CompressionMode.Decompress); for (var y = 0; y < h; y++) { if (z.ReadByte() != 0) throw new FormatException(); z.ReadExactly(px.AsSpan(y * w * 4, w * 4)); } return (w, h, px);
    }
    public void Dispose() => Directory.Delete(Dir, true);
}
