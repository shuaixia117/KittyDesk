namespace KittyDesk.Tests;

/// <summary>检查本机真实素材的行走时共用的部分。环境变量 var 指向 tools/roam-pack 或素材自带脚本生成的多方向包，只读取，不复制进仓库。</summary>
public abstract class LocalWalkPack(string var) : TempDir
{
    protected PetPack Install() { var pets = Path.Combine(Dir, "pets"); var r = PetImport.Import(Environment.GetEnvironmentVariable(var)!, pets, At("2026-03-02 10:00")); Assert.Empty(r.Errors); Assert.All(r.Warnings, w => Assert.Contains("还没有素材", w)); var p = PetPack.Load(Path.Combine(pets, r.Id!)); Assert.Null(PetImport.WhyUnusable(p)); return p; }

    protected sealed class Rig
    {
        public double Now, X; public readonly PetPlayer P; public readonly ViewSwitcher<string> V; public int Done; public readonly List<(string View, string Clip, int Index, string File, double X)> Seen = []; private PetManifest _m; private bool _in;
        public Rig(PetPack p, string view)
        {
            _m = p.Views[view]; P = new(_m, () => Now, new(1)); V = new(P, (_, f, ready) => ready(f), (m, f, start) => { _m = m; _in = true; start(); _in = false; Assert.Equal(P.Action.Frames[P.Index].File, f); Note(); }); V.SetPack(p, view); P.SetManifest(_m); P.Changed += V.Pump; V.Traveled += () => Done++;
            P.FrameShown += (_, _) => { X += (_m.Facing == "right" ? 1 : -1) * P.Forward; if (!_in) Note(); }; P.SetActive(true); Seen.Clear();
        }
        private void Note() => Seen.Add((V.Current, P.Current, P.Index, Path.Combine(_m.Dir, P.Action.Frames[P.Index].File), X));
        public void Run(Func<bool> until) { for (var i = 0; i < 20_000 && !until(); i++) { Now = Math.Max(Now, P.NextDue!.Value); P.Tick(); } Assert.True(until()); }
        public string Clips { get { var l = new List<string>(); foreach (var s in Seen) if (l.Count == 0 || l[^1] != $"{s.View}:{s.Clip}") l.Add($"{s.View}:{s.Clip}"); return string.Join(" ", l); } }
    }

    /// <summary>每次换到另一段时，画面的变化不超过走路时平常一帧的 2.2 倍：要么是同一张站姿，要么是动作里正常的下一帧。</summary>
    protected void Continuous(PetPack p, List<(string View, string Clip, int Index, string File, double X)> s)
    {
        for (var i = 0; i < s.Count - 1; i++) if (s[i].Clip != s[i + 1].Clip || s[i].View != s[i + 1].View) { var d = Difference(s[i].File, s[i + 1].File); Assert.True(d < Usual(p) * 2.2, $"{s[i].View}:{s[i].Clip}/{s[i].Index} → {s[i + 1].View}:{s[i + 1].Clip}/{s[i + 1].Index} 差 {d:0.00}，平时 {Usual(p):0.00}"); }
    }
    private double _usual; private double Usual(PetPack p) { if (_usual > 0) return _usual; var m = p.Views["right"]; var f = m.Actions["walk"].Frames.Select(x => Path.Combine(m.Dir, x.File)).ToList(); return _usual = f.Zip(f.Skip(1), Difference).Average(); }
    protected double Difference(string x, string y) { var (a, b) = (Pixels(x), Pixels(y)); double d = 0; for (var k = 0; k < a.Length; k++) d += Math.Abs(a[k] - b[k]); return d / a.Length; }

    private readonly Dictionary<string, byte[]> _px = [];
    /// <summary>只为比较两张图：解压后去掉行滤波的 RGBA，透明处清零。</summary>
    private byte[] Pixels(string file)
    {
        if (_px.TryGetValue(file, out var px)) return px; var b = File.ReadAllBytes(file); int At32(int i) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(i)); int w = At32(16), h = At32(20); Assert.Equal((8, 6, 0), (b[24], b[25], b[28])); var z = new MemoryStream(); for (var p = 8; p < b.Length; p += At32(p) + 12) if (b.AsSpan(p + 4, 4).SequenceEqual("IDAT"u8)) z.Write(b, p + 8, At32(p)); z.Position = 0;
        using var s = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionMode.Decompress); px = new byte[w * h * 4]; var stride = w * 4;
        for (var y = 0; y < h; y++)
        {
            var f = s.ReadByte(); var o = y * stride; s.ReadExactly(px.AsSpan(o, stride));
            for (var i = 0; i < stride; i++) { int l = i < 4 ? 0 : px[o + i - 4], u = y == 0 ? 0 : px[o + i - stride], c = i < 4 || y == 0 ? 0 : px[o + i - stride - 4], q = l + u - c; var add = f switch { 1 => l, 2 => u, 3 => (l + u) / 2, 4 => Math.Abs(q - l) <= Math.Abs(q - u) && Math.Abs(q - l) <= Math.Abs(q - c) ? l : Math.Abs(q - u) <= Math.Abs(q - c) ? u : c, _ => 0 }; px[o + i] = (byte)(px[o + i] + add); }
        }
        for (var i = 0; i < px.Length; i += 4) if (px[i + 3] == 0) px[i] = px[i + 1] = px[i + 2] = 0; return _px[file] = px;
    }
}
