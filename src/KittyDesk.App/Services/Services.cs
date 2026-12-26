using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace KittyDesk.App.Services;

/// <summary>只记事件名、异常类型和调用位置。异常消息可能带路径或正文，所以不写。</summary>
internal static class Log
{
    private static string? _path; private static readonly Lock Gate = new();
    public static void Init(string root) { var d = Path.Combine(root, "logs"); Directory.CreateDirectory(d); _path = Path.Combine(d, "app.log"); }
    public static void Info(string ev) => Write(ev);
    public static void Error(string ev, Exception e) =>
        Write($"{ev} {e.GetType().Name} 0x{e.HResult:X8} {string.Join(" < ", new StackTrace(e).GetFrames().Take(6).Select(f => f.GetMethod()?.DeclaringType?.Name + "." + f.GetMethod()?.Name))}");
    private static void Write(string s)
    {
        if (_path is null) return;
        try
        {
            lock (Gate)
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > 256 * 1024) File.Move(_path, _path + ".old", true);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {s}\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal static class Clip
{
    /// <summary>剪贴板可能被别的程序短暂占用，重试几次。失败返回 false，由界面说明。</summary>
    public static async Task<bool> SetAsync(object data)
    {
        for (var i = 0; i < 8; i++)
        {
            try
            {
                var o = new DataObject();
                if (data is BitmapSource b) o.SetImage(b); else o.SetText((string)data, TextDataFormat.UnicodeText);
                Clipboard.SetDataObject(o, true);
                return true;
            }
            catch (COMException) { await Task.Delay(60); }
        }
        return false;
    }
}

internal static class Autostart
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "KittyDesk";
    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Run);
        if (on) k.SetValue(Name, $"\"{Environment.ProcessPath}\" --autostart"); else k.DeleteValue(Name, false);
    }
}

internal static class ChatGpt
{
    /// <summary>只打开空白会话，正文不进 URL。没有注册 codex:// 时返回 false。</summary>
    public static bool TryOpen()
    {
        try
        {
            using (var k = Registry.ClassesRoot.OpenSubKey("codex")) if (k?.GetValue("URL Protocol") is null) return false;
            Process.Start(new ProcessStartInfo("codex://threads/new") { UseShellExecute = true });
            return true;
        }
        catch (Exception e) { Log.Error("chatgpt-open", e); return false; }
    }
}

internal static class Ocr
{
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "tessdata");
    public static bool Available => File.Exists(Path.Combine(DataDir, "eng.traineddata"));

    /// <summary>用完即释放引擎，不常驻内存。</summary>
    public static Task<string> ReadAsync(BitmapSource img) => Task.Run(() =>
    {
        // 屏幕文字约 96dpi，放大后识别率明显更好；再转灰度，深色界面反相成白底黑字。
        double k = img.PixelHeight < 1400 && img.PixelWidth < 2200 ? 3 : img.PixelWidth < 3500 ? 2 : 1;
        BitmapSource s = new TransformedBitmap(img, new ScaleTransform(k, k));
        s = new FormatConvertedBitmap(s, PixelFormats.Gray8, null, 0);
        int w = s.PixelWidth, h = s.PixelHeight, pad = 30;
        var px = new byte[w * h]; s.CopyPixels(px, w, 0);
        long sum = 0; foreach (var b in px) sum += b;
        if (sum / px.Length < 110) for (var i = 0; i < px.Length; i++) px[i] = (byte)(255 - px[i]);
        // 贴边的文字容易漏，四周补一圈底色。
        int W = w + pad * 2, H = h + pad * 2; var full = new byte[W * H]; Array.Fill(full, px[0]);
        for (var y = 0; y < h; y++) Array.Copy(px, y * w, full, (y + pad) * W + pad, w);
        // 原生库按 ANSI 解析路径，程序放在中文目录时会打不开模型；切到程序目录后用纯英文的相对路径。
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        using var engine = new TesseractOCR.Engine("tessdata", TesseractOCR.Enums.Language.English, TesseractOCR.Enums.EngineMode.LstmOnly);
        using var pix = TesseractOCR.Pix.Image.LoadFromMemory(GrayBmp(full, W, H));
        using var page = engine.Process(pix, h / k < 60 ? TesseractOCR.Enums.PageSegMode.SingleBlock : TesseractOCR.Enums.PageSegMode.Auto);
        return page.Text.Replace("\r\n", "\n").Trim();
    });

    /// <summary>8 位灰度 BMP。格式简单，自己写可以省掉系统编码器对灰度支持不一致的问题。</summary>
    private static byte[] GrayBmp(byte[] px, int w, int h)
    {
        int stride = (w + 3) & ~3, off = 54 + 1024; var b = new byte[off + stride * h];
        void I(int at, int v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        b[0] = (byte)'B'; b[1] = (byte)'M'; I(2, b.Length); I(10, off); I(14, 40); I(18, w); I(22, h); b[26] = 1; b[28] = 8; I(34, stride * h); I(38, 11811); I(42, 11811); I(46, 256);
        for (var i = 0; i < 256; i++) b[54 + i * 4] = b[55 + i * 4] = b[56 + i * 4] = (byte)i;
        for (var y = 0; y < h; y++) Buffer.BlockCopy(px, y * w, b, off + (h - 1 - y) * stride, w);
        return b;
    }
}
