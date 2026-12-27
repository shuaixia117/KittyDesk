using System.Buffers.Binary;
using System.IO.Compression;

namespace KittyDesk.Core;

/// <param name="Log">跳过、停用和拒绝的原因，写进日志用。</param>
public sealed record ImportResult(string? Id, List<string> Errors, List<string> Warnings, List<string> Log);

/// <summary>导入素材文件夹。全部检查通过后才写入用户目录；失败时不留文件，正在用的猫不受影响。</summary>
public static class PetImport
{
    /// <param name="decode">用实际显示图片的解码器再打开一次，返回尺寸；打不开就抛异常。</param>
    public static ImportResult Import(string source, string petsDir, DateTime now, Func<string, (int W, int H)>? decode = null)
    {
        string? tmp = null;
        try
        {
            if (!File.Exists(Path.Combine(source, "pet.json"))) return Reject(["这个文件夹里没有 pet.json。请选择直接含有它的那一层。"]);
            var p = PetPack.Load(source); var (err, warn) = p.Validate(); if (err.Count > 0) return Reject(err, warn, p.Log);
            foreach (var (view, m) in p.Views) CheckImages(m, view == "" ? "" : view + " · ", err, warn, decode); if (err.Count > 0) return Reject(err, warn, p.Log);

            // 只复制清单里用到的帧，原片之类的其他文件不会被带进来。先写临时目录，齐了再改名。
            var name = string.Concat(new DirectoryInfo(source).Name.Split(Path.GetInvalidFileNameChars())); var id = $"{(name == "" ? "pet" : name)}-{now:MMddHHmmss}";
            for (var i = 2; Directory.Exists(Path.Combine(petsDir, id)); i++) id = $"{name}-{now:MMddHHmmss}-{i}";
            tmp = Path.Combine(petsDir, $".tmp-{Guid.NewGuid():N}"); Directory.CreateDirectory(tmp);
            void Copy(string from) { var t = Path.Combine(tmp!, Path.GetRelativePath(p.Dir, from)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(from, t, true); }
            Copy(Path.Combine(p.Dir, "pet.json"));
            foreach (var m in p.Views.Values) { if (p.Multi) Copy(Path.Combine(m.Dir, "pet.json")); foreach (var f in Files(m)) Copy(Path.Combine(m.Dir, f)); }
            Directory.Move(tmp, Path.Combine(petsDir, id)); tmp = null;
            return new(id, err, warn, [.. p.Log]);
        }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException) { return Reject([Explain(e)]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Reject([Explain(e)]); }
        finally { if (tmp is not null) try { Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    private static ImportResult Reject(List<string> err, List<string>? warn = null, List<string>? log = null) =>
        new(null, err, warn ?? [], [.. err.Take(20).Select(e => "拒绝：" + e), .. err.Count > 20 ? [$"拒绝：另有 {err.Count - 20} 处错误"] : Array.Empty<string>(), .. log ?? []]);

    /// <summary>读清单或读写文件出错时的说明。只写位置和类型，不带文件内容与本机路径。</summary>
    public static string Explain(Exception e) => e switch
    {
        System.Text.Json.JsonException j => $"pet.json 读不懂{(j.LineNumber is { } n ? $"，问题在第 {n + 1} 行第 {j.BytePositionInLine + 1} 个字节附近" : "")}{(j.Path is { Length: > 1 } p ? $"（{p}）" : "")}。请确认它是 UTF-8 编码、格式完整的 JSON，字段类型也正确。",
        FormatException => "pet.json 读不懂。请确认它是 UTF-8 编码、格式完整的 JSON。",
        _ => $"读写文件失败（{e.GetType().Name}）。请检查素材是否被占用，以及磁盘空间是否足够。"
    };

    /// <summary>启动时的快速检查：清单正确、待机可用且首帧完好。能用时返回空，否则返回原因。逐张检查只在导入时做。</summary>
    public static string? WhyUnusable(PetManifest m, bool partial = false)
    {
        if (m.Validate(partial).Errors is { Count: > 0 } err) return string.Join(" ", err.Take(5));
        var f = m.Actions["idle"].Frames[0].File;
        try { var (w, h, _) = PngFile.Check(Path.Combine(m.Dir, f)); return w == m.CanvasWidth && h == m.CanvasHeight ? null : $"待机首帧 {f} 的尺寸是 {w}×{h}，与画布不符。"; }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { return $"待机首帧 {f} 打不开（{(e is FormatException ? e.Message : e.GetType().Name)}）"; }
    }
    /// <summary>多视角包逐个方向检查，不能用的方向去掉，剩下至少一个就算能用。</summary>
    public static string? WhyUnusable(PetPack p)
    {
        if (!p.Multi) { var m = p.Views[""]; var why = WhyUnusable(m); p.Log.Clear(); p.Log.AddRange(m.Log); return why; }
        foreach (var e in p.Validate().Errors) p.Log.Add("问题 " + e);
        foreach (var (d, m) in p.Views.ToList()) if (WhyUnusable(m, true) is { } why) p.Drop(d, why);
        return p.Views.Count > 0 ? null : "没有一个方向能用。";
    }
    public static bool IsUsable(PetManifest m) => WhyUnusable(m) is null;

    private static List<string> Files(PetManifest m) => [.. m.Actions.Values.Concat(m.Turns.Values).SelectMany(a => a.Present).Select(f => f.File).Distinct()];

    private static void CheckImages(PetManifest m, string at, List<string> err, List<string> warn, Func<string, (int W, int H)>? decode)
    {
        var opaque = 0;
        foreach (var f in Files(m))
        {
            var path = Path.Combine(m.Dir, f);
            try
            {
                var (w, h, alpha) = PngFile.Check(path);
                if (w != m.CanvasWidth || h != m.CanvasHeight) { err.Add($"{at}{f}：尺寸是 {w}×{h}，应与画布 {m.CanvasWidth}×{m.CanvasHeight} 一致。"); continue; }
                if (!alpha) opaque++;
                if (decode is not null && decode(path) != (w, h)) err.Add($"{at}{f}：实际解码的尺寸不对。");
            }
            catch (FormatException e) { err.Add($"{at}{f}：{e.Message}"); }
            catch (Exception) { err.Add($"{at}{f}：无法解码。"); }
        }
        if (opaque > 0) warn.Add($"{at}有 {opaque} 张图没有透明通道，桌面上会看到方形底色。");
    }
}

/// <summary>完整走一遍 PNG：结构、校验和、解压后的像素行数。显示仍由系统解码器负责。</summary>
public static class PngFile
{
    private static readonly uint[] Crc = [.. Enumerable.Range(0, 256).Select(n => { var c = (uint)n; for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; })];

    public static (int W, int H, bool Alpha) Check(string path)
    {
        var b = File.ReadAllBytes(path); ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (b.Length < 8 || !b.AsSpan(0, 8).SequenceEqual(sig)) throw new FormatException("不是 PNG 文件。");
        int w = 0, h = 0, depth = 0, type = 0, lace = 0; bool alpha = false, end = false, palette = false; using var z = new MemoryStream();
        for (var p = 8; !end;)
        {
            if (p + 12 > b.Length) throw new FormatException("文件不完整。");
            var len = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p)); if (len > b.Length - p - 12) throw new FormatException("文件不完整。");
            var n = (int)len; var id = System.Text.Encoding.ASCII.GetString(b, p + 4, 4); var d = b.AsSpan(p + 8, n);
            var c = ~0u; foreach (var x in b.AsSpan(p + 4, n + 4)) c = Crc[(c ^ x) & 255] ^ (c >> 8);
            if (~c != BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p + 8 + n))) throw new FormatException("数据已损坏。");
            if (w == 0 && id != "IHDR") throw new FormatException("数据已损坏。");
            switch (id)
            {
                case "IHDR":
                    if (n != 13) throw new FormatException("数据已损坏。");
                    w = BinaryPrimitives.ReadInt32BigEndian(d); h = BinaryPrimitives.ReadInt32BigEndian(d[4..]); (depth, type, lace) = (d[8], d[9], d[12]);
                    if (w is < 1 or > 8192 || h is < 1 or > 8192) throw new FormatException("图片尺寸无效或过大。");
                    var ok = type switch { 0 => depth is 1 or 2 or 4 or 8 or 16, 3 => depth is 1 or 2 or 4 or 8, 2 or 4 or 6 => depth is 8 or 16, _ => false };
                    if (!ok || d[10] != 0 || d[11] != 0 || lace > 1) throw new FormatException("不支持的 PNG 格式。");
                    alpha = type is 4 or 6; break;
                case "PLTE": palette = true; break;
                case "tRNS": alpha = true; break;
                case "IDAT": z.Write(d); break;
                case "IEND": end = true; break;
            }
            p += n + 12;
        }
        if (type == 3 && !palette) throw new FormatException("数据已损坏。");
        CheckPixels(z, w, h, depth * type switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 }, lace == 1);
        return (w, h, alpha);
    }

    private static void CheckPixels(MemoryStream z, int w, int h, int bits, bool lace)
    {
        z.Position = 0;
        try
        {
            using var s = new ZLibStream(z, CompressionMode.Decompress); var row = new byte[((long)w * bits + 7) / 8 + 1];
            (int X, int Y, int Dx, int Dy)[] passes = lace ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)] : [(0, 0, 1, 1)];
            foreach (var (x, y, dx, dy) in passes)
            {
                int pw = (w - x + dx - 1) / dx, ph = (h - y + dy - 1) / dy; if (pw <= 0) continue;
                var n = (int)(((long)pw * bits + 7) / 8) + 1;
                for (var i = 0; i < ph; i++) { s.ReadExactly(row, 0, n); if (row[0] > 4) throw new FormatException("像素数据已损坏。"); }
            }
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { throw new FormatException("像素数据不完整或已损坏。"); }
    }
}
