using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KittyDesk.App.Platform;
using KittyDesk.App.Services;
using KittyDesk.Core;

namespace KittyDesk.App.Views;

internal sealed class CardContext
{
    public required Func<Profile> Profile; public required Func<Glossary> Glossary;
    public required Action<string, string> Prefer; public required Action OpenSettings; public required Func<Task<string?>> PickOcr;
}

/// <summary>翻译卡片。每一段结果都写明来自哪里：术语表、本地模型，还是她自己去 ChatGPT 看。</summary>
internal sealed class TranslateCard
{
    private readonly CardContext _c; private readonly Window _w; private readonly TextBox _src; private readonly TextBlock _note; private readonly StackPanel _terms = new(), _out = new(), _actions = new();
    private readonly Image _ocrImg = new() { MaxHeight = 90, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private TranslateMode _mode; private CancellationTokenSource? _cts;
    public Window Window => _w;

    public TranslateCard(CardContext c)
    {
        _c = c; _mode = Prompts.ParseMode(c.Profile().Translation.DefaultMode);
        _src = new() { Style = Ui.Style("Area"), MinHeight = 46, MaxHeight = 120, FontSize = 13, MaxLength = 20000 };
        _note = Ui.Text("", style: "Dim", m: new(0, 0, 0, 8)); _note.Visibility = Visibility.Collapsed;
        var seg = new Border { CornerRadius = new(9), Padding = new(3) }; seg.SetResourceReference(Border.BackgroundProperty, "Soft"); var segRow = new StackPanel { Orientation = Orientation.Horizontal }; seg.Child = segRow;
        foreach (var (m, s) in new[] { (TranslateMode.Paper, "论文"), (TranslateMode.Software, "软件"), (TranslateMode.Error, "报错") })
        {
            var r = new RadioButton { Style = Ui.Style("Seg"), Content = s, IsChecked = m == _mode, GroupName = "mode" + GetHashCode() };
            r.Checked += (_, _) => { _mode = m; Refresh(); }; segRow.Children.Add(r);
        }
        var head = new DockPanel { Margin = new(0, 0, 0, 10), Background = Brushes.Transparent, LastChildFill = false };
        DockPanel.SetDock(seg, Dock.Left); head.Children.Add(seg); var x = Ui.Button("关闭", Close, "Ghost", new(0)); DockPanel.SetDock(x, Dock.Right); head.Children.Add(x);
        var body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420, Content = Ui.Col(_terms, _out) };
        _w = Ui.CardShell(Ui.Col(head, _note, _ocrImg, _src, _actions, body), 400, true);
        Ui.DragBy(_w, head);
        _src.TextChanged += (_, _) => { _cts?.Cancel(); Refresh(); };
        // 平时不抢焦点；她点进文字框要改字时才激活。
        _src.PreviewMouseDown += (_, _) => Focusable();
        _w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        _w.Closed += (_, _) => _cts?.Cancel();
    }

    private void Focusable() { Native.SetForegroundWindow(Native.Handle(_w)); _w.Activate(); }
    private void Close() => _w.Close();

    public void Set(string text, string? note, System.Windows.Media.Imaging.BitmapSource? image = null)
    {
        _note.Text = note ?? ""; _note.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
        _ocrImg.Source = image; _ocrImg.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        if (_src.Text == text) Refresh(); else _src.Text = text;
    }

    private void Refresh()
    {
        _out.Children.Clear(); _terms.Children.Clear(); _actions.Children.Clear();
        var text = _src.Text.Trim(); var g = _c.Glossary();
        if (text == "")
        {
            _actions.Children.Add(With(Ui.Wrap(Ui.Button("框选识字", async () => { if (await _c.PickOcr() is { } t) Focusable(); }, "Primary"),
                Ui.Button("粘贴原文", Paste)), new(0, 10, 0, 0)));
            return;
        }
        var exact = _c.Profile().Translation.LookupGlossaryFirst ? g.Exact(text) : [];
        if (exact.Count > 0)
        {
            foreach (var t in exact.Take(3))
            {
                var zh = Ui.Text(t.Chinese, 18); zh.FontWeight = FontWeights.SemiBold;
                _terms.Children.Add(With(Ui.Col(Ui.Text(t.English, style: "Dim"), zh, Ui.Text(string.Join("　", new[] { t.Note, t.Context == "" ? "" : $"〔{t.Context}〕" }.Where(s => s != "")), 13)), new(0, 12, 0, 0)));
            }
            _terms.Children.Add(Source("来自本机术语表"));
            _terms.Children.Add(EditTerm(exact[0].English, exact[0].Chinese));
        }
        else
        {
            var hits = g.FindIn(text);
            if (hits.Count > 0)
            {
                _terms.Children.Add(With(Ui.Text("文中的术语", style: "Dim"), new(0, 12, 0, 4)));
                foreach (var t in hits.Take(8)) { var line = Ui.Text($"{t.English}　{t.Chinese}", 13); if (t.Note != "") line.ToolTip = t.Note; _terms.Children.Add(line); }
                _terms.Children.Add(Source("以上只是查词，不是全文翻译"));
            }
            else if (text.Length <= 60 && !text.Contains('\n')) _terms.Children.Add(EditTerm(text, ""));
        }
        var tr = _c.Profile().Translation; var local = tr.LocalModelEnabled && !string.IsNullOrWhiteSpace(tr.LocalModel);
        var row = new WrapPanel { Margin = new(0, 10, 0, 0) };
        var b1 = Ui.Button("在猫旁翻译", () => _ = LocalAsync(), "Primary", new(0, 0, 8, 6)); b1.IsEnabled = local; row.Children.Add(b1);
        row.Children.Add(Ui.Button("交给 ChatGPT", Handoff, null, new(0, 0, 8, 6)));
        if (_mode == TranslateMode.Paper && _src.Text.Contains('\n')) row.Children.Add(Ui.Button("接上断行", () => _src.Text = TextRepair.JoinLines(_src.Text), "Ghost", new(0, 0, 0, 6)));
        _actions.Children.Add(row);
        if (!local) _actions.Children.Add(Link("本地全文翻译未启用。仍可查词，或交给 ChatGPT。", "去设置", _c.OpenSettings));
        if (text.Length > Prompts.MaxChars) _actions.Children.Add(Warn($"原文超过 {Prompts.MaxChars} 字符，请分段翻译。"));
    }

    private void Paste()
    {
        try { if (Clipboard.ContainsText()) { _src.Text = Clipboard.GetText().Trim(); Focusable(); } else Set("", "剪贴板里没有文字。"); }
        catch (System.Runtime.InteropServices.COMException) { Set("", "剪贴板正被别的程序占用，请再点一次。"); }
    }

    private async Task LocalAsync()
    {
        var text = _src.Text.Trim(); var tr = _c.Profile().Translation;
        if (text.Length > Prompts.MaxChars) return;
        _cts?.Cancel(); var cts = _cts = new();
        _out.Children.Clear();
        var result = new TextBox { Style = Ui.Style("ReadText"), Margin = new(0, 12, 0, 0) };
        var wait = Ui.Row(Ui.Text($"{tr.LocalModel} 正在翻译…", style: "Dim"), Ui.Button("取消", cts.Cancel, "Ghost")); ((TextBlock)wait.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        _out.Children.Add(result); _out.Children.Add(wait);
        try
        {
            using var cl = new OllamaClient(tr.OllamaPort);
            var ui = new Progress<string>(s => { if (!cts.IsCancellationRequested && _cts == cts) result.Text = s; });
            var done = await cl.ChatAsync(tr.LocalModel!, Prompts.System(_mode), Prompts.User(text, _c.Glossary().FindIn(text)), tr.KeepAliveMinutes, TimeSpan.FromSeconds(tr.TimeoutSeconds), s => ((IProgress<string>)ui).Report(s), cts.Token);
            if (_cts != cts) return;
            _cts = null; _out.Children.Clear(); // 之后迟到的进度不再写入
            _out.Children.Add(new TextBox { Style = Ui.Style("ReadText"), Margin = new(0, 12, 0, 0), Text = done });
            _out.Children.Add(Source($"来自本机模型 {tr.LocalModel}，请对照原文"));
            if (_mode != TranslateMode.Software && FidelityCheck.Missing(text, done) is { Count: > 0 } miss) _out.Children.Add(Warn("译文里没找到这些原文内容，请核对：" + string.Join("、", miss.Take(8))));
            _out.Children.Add(With(Ui.Row(Ui.Button("复制译文", async () => { await Clip.SetAsync(done); }, "Ghost", new(-8, 0, 0, 0))), new(0, 4, 0, 0)));
        }
        catch (OperationCanceledException) { if (_cts == cts) { _out.Children.Clear(); _out.Children.Add(Source("已取消，原文还在。")); } }
        catch (LocalModelException e) { Log.Info("local-model " + e.Kind); if (_cts == cts) { _out.Children.Clear(); _out.Children.Add(Warn(e.Message)); } }
    }

    private void Handoff()
    {
        var text = _src.Text.Trim(); if (text.Length > Prompts.MaxChars) return;
        _cts?.Cancel(); _out.Children.Clear();
        var box = new TextBox { Style = Ui.Style("Area"), MaxHeight = 170, FontSize = 12, Text = Prompts.ForChatGpt(_mode, text, _c.Glossary().FindIn(text)) };
        box.PreviewMouseDown += (_, _) => Focusable();
        _out.Children.Add(With(Ui.Text("下面这些会被复制，可以先改。粘贴和发送由你来做。", style: "Dim"), new(0, 12, 0, 6)));
        _out.Children.Add(box);
        var status = Ui.Text("", style: "Dim", m: new(0, 6, 0, 0));
        _out.Children.Add(With(Ui.Row(Ui.Button("复制并打开 ChatGPT", async () =>
        {
            if (!await Clip.SetAsync(box.Text)) { status.Text = "剪贴板正被占用，没有复制成功，请再点一次。"; return; }
            status.Text = ChatGpt.TryOpen() ? "已复制，并请求打开 ChatGPT 的空白会话。请粘贴、检查后发送，译文在 ChatGPT 里看。"
                : "已复制。没有找到能直接打开的 ChatGPT 桌面版，请手动打开后粘贴。译文在 ChatGPT 里看。";
        }, "Primary")), new(0, 8, 0, 0)));
        _out.Children.Add(status);
    }

    private UIElement EditTerm(string en, string zh)
    {
        var holder = new StackPanel { Margin = new(0, 6, 0, 0) };
        holder.Children.Add(Ui.Row(Ui.Button(zh == "" ? "加进术语表" : "改成我的译法", () =>
        {
            holder.Children.Clear(); var b = new TextBox { Text = zh, Width = 200, Margin = new(0, 0, 8, 0) }; b.PreviewMouseDown += (_, _) => Focusable();
            void Save() { if (b.Text.Trim() != "") { _c.Prefer(en, b.Text.Trim()); Refresh(); } }
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
            holder.Children.Add(Ui.Row(b, Ui.Button("保存", Save, "Primary"))); Focusable(); b.Focus(); b.SelectAll();
        }, "Ghost", new(-8, 0, 0, 0))));
        return holder;
    }

    private static T With<T>(T e, Thickness m) where T : FrameworkElement { e.Margin = m; return e; }
    private static TextBlock Source(string s) => Ui.Text(s, style: "Dim", m: new(0, 5, 0, 0));
    private static TextBlock Warn(string s) { var t = Ui.Text(s, 13, m: new(0, 8, 0, 0)); t.SetResourceReference(TextBlock.ForegroundProperty, "Warn"); return t; }
    private static UIElement Link(string s, string link, Action a) => Ui.Wrap(new Border { Padding = new(0, 6, 0, 0), Child = Ui.Text(s, style: "Dim") }, Ui.Button(link, a, "Ghost"));
}
