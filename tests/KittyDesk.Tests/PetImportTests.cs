using System.Buffers.Binary;
using System.IO.Compression;
namespace KittyDesk.Tests;

public class PetImportTests : TempDir
{
    private string Src => Path.Combine(Dir, "我的 猫"); private string Pets => Path.Combine(Dir, "pets");
    private static readonly DateTime Now = At("2026-03-02 10:00");

    /// <summary>测试用色块。只验证程序，不代表美术。</summary>
    internal static byte[] Png(int w, int h, byte type = 6, bool cut = false)
    {
        var o = new MemoryStream(); o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string t, byte[] d) { var b = new byte[12 + d.Length]; BinaryPrimitives.WriteInt32BigEndian(b, d.Length); System.Text.Encoding.ASCII.GetBytes(t, b.AsSpan(4)); d.CopyTo(b, 8); uint c = ~0u; foreach (var x in b.AsSpan(4, 4 + d.Length)) { c ^= x; for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; } BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8 + d.Length), ~c); o.Write(b); }
        var ih = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(ih, w); BinaryPrimitives.WriteInt32BigEndian(ih.AsSpan(4), h); ih[8] = 8; ih[9] = type; Chunk("IHDR", ih);
        var raw = new byte[(w * (type == 6 ? 4 : 3) + 1) * (cut ? h / 2 : h)]; var z = new MemoryStream(); using (var s = new ZLibStream(z, CompressionLevel.Fastest, true)) s.Write(raw); Chunk("IDAT", z.ToArray()); Chunk("IEND", []); return o.ToArray();
    }
    private void Put(string f, byte[] b) { var p = Path.Combine(Src, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, b); }
    private void Json(string s) { Directory.CreateDirectory(Src); File.WriteAllText(Path.Combine(Src, "pet.json"), s); }
    private ImportResult Go() => PetImport.Import(Src, Pets, Now);
    private void Rejected(string word) { var r = Go(); Assert.Null(r.Id); Assert.Contains(r.Errors, e => e.Contains(word)); Assert.True(!Directory.Exists(Pets) || Directory.GetFileSystemEntries(Pets).Length == 0, "留下了半套素材"); }

    // 备忘录第 4 节的示例，原样使用。
    private const string Two = """{"name":"动作接入样例","prototype":true,"canvasWidth":512,"canvasHeight":512,"bodyHeight":410,"facing":"left","anchor":{"x":256,"y":460},"actions":{"idle":{"loop":true,"frames":[{"file":"idle/0000.png","ms":1000}],"zones":{"head":{"x":96,"y":62,"w":178,"h":150}}},"petHead":{"loop":false,"next":"idle","frames":[{"file":"pet_head/0000.png","ms":100},{"file":"pet_head/0001.png","ms":100}]}}}""";
    private const string One = """{"name":"单图","canvasWidth":512,"canvasHeight":512,"actions":{"idle":{"loop":true,"frames":[{"file":"idle/0000.png","ms":1000}]}}}""";
    private void TwoPack() { Json(Two); foreach (var f in new[] { "idle/0000.png", "pet_head/0000.png", "pet_head/0001.png" }) Put(f, Png(512, 512)); }

    [Fact] public void 单图包可导入()
    { Json(One); Put("idle/0000.png", Png(512, 512)); var r = Go(); Assert.Empty(r.Errors); var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); Assert.Empty(m.Validate().Errors); Assert.Equal("idle", m.Resolve("petHead")); }
    [Fact] public void 两动作包可导入_只带走清单里的文件()
    {
        TwoPack(); Put("原片.png", Png(9, 9)); Put("IMG_001.mov", [1]); var r = Go(); Assert.Empty(r.Errors); var to = Path.Combine(Pets, r.Id!);
        Assert.Equal(4, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length); Assert.Equal("petHead", PetManifest.Load(to) is var m && m.Validate().Errors.Count == 0 ? m.Resolve("petHead") : "");
    }
    [Fact] public void 缺帧仍可导入并提醒() { TwoPack(); File.Delete(Path.Combine(Src, "pet_head/0001.png")); var r = Go(); Assert.NotNull(r.Id); Assert.Contains(r.Warnings, w => w.Contains("pet_head/0001.png")); }
    [Fact] public void 画布尺寸不符要拒绝() { TwoPack(); Put("pet_head/0001.png", Png(500, 512)); Rejected("500×512"); }
    [Fact] public void 空文件要拒绝() { TwoPack(); Put("idle/0000.png", []); Rejected("idle/0000.png"); }
    [Fact] public void 改了扩展名的JPG要拒绝() { TwoPack(); Put("pet_head/0000.png", [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[100]]); Rejected("PNG"); }
    [Fact] public void 下载不完整的PNG要拒绝() { TwoPack(); Put("pet_head/0000.png", Png(512, 512)[..^30]); Rejected("pet_head/0000.png"); }
    [Fact] public void 像素数据损坏要拒绝() { TwoPack(); var b = Png(512, 512); b[60] ^= 0xFF; Put("pet_head/0000.png", b); Rejected("pet_head/0000.png"); }
    [Fact] public void 像素行数不够要拒绝() { TwoPack(); Put("pet_head/0000.png", Png(512, 512, cut: true)); Rejected("pet_head/0000.png"); }
    [Fact] public void 没有透明通道要提醒() { TwoPack(); Put("idle/0000.png", Png(512, 512, 2)); var r = Go(); Assert.NotNull(r.Id); Assert.Contains(r.Warnings, w => w.Contains("透明")); }
    [Fact] public void 系统解码器打不开也要拒绝() { TwoPack(); var r = PetImport.Import(Src, Pets, Now, f => f.EndsWith("0001.png") ? throw new NotSupportedException() : (512, 512)); Assert.Null(r.Id); Assert.Contains(r.Errors, e => e.Contains("pet_head/0001.png")); }
    [Theory, InlineData("""{"canvasWidth":512,"canvasHeight":512,"actions":null}"""), InlineData("""{"canvasWidth":512,"canvasHeight":512,"actions":{"idle":null}}"""), InlineData("""{"canvasWidth":512,"canvasHeight":512,"actions":{"idle":{"frames":[null,{"file":null}]}}}"""), InlineData("null"), InlineData("{")]
    public void 清单残缺时给出错误而不是崩溃(string json) { Json(json); Rejected(""); }
    [Fact] public void 没有清单时说明原因() { Directory.CreateDirectory(Src); Rejected("pet.json"); }
    [Fact] public void 导入后待机首帧坏了_启动时不再使用()
    { TwoPack(); var m = PetManifest.Load(Path.Combine(Pets, Go().Id!)); Assert.True(PetImport.IsUsable(m)); File.WriteAllBytes(Path.Combine(m.Dir, "idle/0000.png"), [1]); Assert.False(PetImport.IsUsable(m)); }
    [Fact] public void 同一秒导入两次互不覆盖() { TwoPack(); Assert.NotEqual(Go().Id, Go().Id); Assert.Equal(2, Directory.GetDirectories(Pets).Length); }
    /// <summary>压缩包由 tools/pet-studio/test_export.cjs 在浏览器里从素材工具导出，内容是色块。</summary>
    [Fact] public void 素材工具导出的包解压后可直接导入()
    {
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "fixtures", "studio-export.zip"), Src); var r = Go(); Assert.Empty(r.Errors); Assert.DoesNotContain(r.Warnings, w => w.Contains("点击区") || w.Contains("缺少") || w.Contains("透明"));
        var m = PetManifest.Load(Path.Combine(Pets, r.Id!)); m.Validate(); Assert.Equal(("petHead", 3, 5), (m.Resolve("petHead"), m.Actions["petHead"].Frames.Count, m.Actions["idle"].Frames.Count));
        Assert.Equal(Zone.Head, GestureRecognizer.Hit(m.Actions["idle"].Zones, 36, 28, false, false)); Assert.Equal(208, m.Actions["idle"].Frames.Sum(f => f.Ms));
    }
    [Fact] public void 占位猫整包通过检查()
    { var r = PetImport.Import(Path.Combine(AppContext.BaseDirectory, "placeholder"), Pets, Now); Assert.Empty(r.Errors); Assert.Empty(r.Warnings); Assert.Equal(125, Directory.GetFiles(Path.Combine(Pets, r.Id!), "*", SearchOption.AllDirectories).Length); }
}
