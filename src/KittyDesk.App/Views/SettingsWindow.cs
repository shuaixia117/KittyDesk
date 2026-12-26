using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KittyDesk.App.Platform;
using KittyDesk.App.Services;
using KittyDesk.Core;
using Microsoft.Win32;

namespace KittyDesk.App.Views;

internal sealed class SettingsWindow : Window
{
    private readonly AppController _c; private Profile _p; private readonly ListBox _nav = new() { Width = 132, Margin = new(12, 14, 6, 14) }; private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(18, 18, 22, 18), Focusable = false };
    private readonly TextBlock _status = Ui.Text("", style: "Dim"); private readonly List<Func<string?>> _commit = []; private readonly List<Func<UIElement>> _pages;
    private List<Term> _terms; private bool _termsDirty; private readonly Dictionary<int, UIElement> _built = [];

    public SettingsWindow(AppController c)
    {
        _c = c; _p = c.Profile.Clone(); _terms = CopyTerms();
        Title = "小猫来接班 · 设置"; Width = 720; Height = 560; MinWidth = 600; MinHeight = 420; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Ui.Inherit(this); SetResourceReference(BackgroundProperty, "Card"); UseLayoutRounding = true;
        SourceInitialized += (_, _) => Native.DarkTitle(this, Ui.Dark);
        _pages = [Cat, Reminders, Keys, Translate, Letters, Terms, Skins, Data];
        foreach (var s in new[] { "小猫和我们", "提醒", "快捷键", "翻译", "小纸条", "术语表", "动作与素材", "数据与测试" }) _nav.Items.Add(s);
        _nav.SelectionChanged += (_, _) => { if (_nav.SelectedIndex < 0) return; if (!_built.TryGetValue(_nav.SelectedIndex, out var e)) _built[_nav.SelectedIndex] = e = _pages[_nav.SelectedIndex](); _page.Content = e; _page.ScrollToTop(); };
        var save = Ui.Row(Ui.Button("保存", Save, "Primary"), Ui.Button("关闭", Close, "Ghost"));
        var foot = new DockPanel { Margin = new(18, 10, 18, 14) }; DockPanel.SetDock(save, Dock.Right); foot.Children.Add(save); _status.VerticalAlignment = VerticalAlignment.Center; foot.Children.Add(_status);
        var root = new DockPanel(); DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot); DockPanel.SetDock(_nav, Dock.Left); root.Children.Add(_nav); root.Children.Add(_page); Content = root;
    }

    public void SelectTab(int i) => _nav.SelectedIndex = i;
    private List<Term> CopyTerms() => _c.Glossary.Terms.Select(t => new Term { English = t.English, Chinese = t.Chinese, Context = t.Context, Note = t.Note, Mine = t.Mine }).ToList();

    private void Save()
    {
        foreach (var f in _commit) if (f() is { } err) { _status.Text = err; return; }
        try
        {
            if (_termsDirty) { _c.SetGlossary(_terms); _termsDirty = false; }
            var bad = _c.Apply(_p.Clone().Normalize());
            _status.Text = bad.Count == 0 ? "已保存。" : $"已保存，但 {string.Join("、", bad.Select(b => b.Key))} 被占用了，请换一个快捷键。";
            if (bad.Count > 0) SelectTab(2);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("settings-save", e); _status.Text = "没能写入设置文件，改动还没保存。请稍后再试。"; }
    }

    // ---- 小组件 ----
    private static StackPanel Page(string title, params UIElement[] c) { var p = Ui.Col(Ui.Text(title, style: "H2")); foreach (var x in c) p.Children.Add(x); return p; }
    private static StackPanel Field(string label, UIElement e, string? hint = null)
    {
        var p = Ui.Col(Ui.Text(label, 13, m: new(0, 0, 0, 3)), e); if (hint is not null) p.Children.Add(Ui.Text(hint, style: "Dim", m: new(0, 3, 0, 0))); p.Margin = new(0, 0, 0, 13); return p;
    }
    private static TextBox Box(string v, Action<string> set, double w = 300, bool area = false)
    { var t = new TextBox { Text = v, Width = w, HorizontalAlignment = HorizontalAlignment.Left }; if (area) { t.Style = Ui.Style("Area"); t.MinHeight = 56; t.MaxHeight = 150; } t.TextChanged += (_, _) => set(t.Text); return t; }
    private static CheckBox Check(string s, bool v, Action<bool> set) { var c = new CheckBox { Content = s, IsChecked = v }; c.Click += (_, _) => set(c.IsChecked == true); return c; }
    private static ComboBox Pick<T>(IEnumerable<(string, T)> o, T cur, Action<T> set, double w = 220)
    { var l = o.ToList(); var c = new ComboBox { Width = w, HorizontalAlignment = HorizontalAlignment.Left }; foreach (var (s, _) in l) c.Items.Add(s); c.SelectedIndex = l.FindIndex(x => Equals(x.Item2, cur)); c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) set(l[c.SelectedIndex].Item2); }; return c; }

    // ---- 各页 ----
    private UIElement Cat()
    {
        var size = new Slider { Minimum = PetSettings.MinHeight, Maximum = PetSettings.MaxHeight, Value = _p.Pet.HeightDip, Width = 300, HorizontalAlignment = HorizontalAlignment.Left, SmallChange = 5, LargeChange = 20 };
        var label = Ui.Text($"{_p.Pet.HeightDip:0}", style: "Dim"); size.ValueChanged += (_, _) => { _p.Pet.HeightDip = Math.Round(size.Value); label.Text = $"{size.Value:0}"; };
        var wav = Ui.Text(_p.Pet.PurrSoundPath is null ? "还没选录音" : Path.GetFileName(_p.Pet.PurrSoundPath), style: "Dim");
        return Page("小猫和我们",
            Field("猫的名字", Box(_p.CatName, v => _p.CatName = v)), Field("怎么称呼你", Box(_p.Nickname, v => _p.Nickname = v), "提醒和小纸条里会这样叫你。留空就不加称呼。"),
            Field("小纸条的署名", Box(_p.Signature, v => _p.Signature = v)), Field("猫的高度", Ui.Row(size, With(label, new(10, 3, 0, 0))), "也可以按住 Ctrl 在猫身上滚动滚轮。"),
            Field("动态效果", Pick([("跟随系统", "system"), ("减少动态", "on"), ("始终开启", "off")], _p.Pet.ReducedMotion, v => _p.Pet.ReducedMotion = v), "减少动态后，小猫只换姿势，不连续播放，也不玩球。"),
            Check("开机时让小猫来上班", _p.Pet.StartWithWindows, v => _p.Pet.StartWithWindows = v), Check("打开声音", _p.Pet.SoundEnabled, v => _p.Pet.SoundEnabled = v),
            With(Ui.Row(Ui.Button("选择呼噜录音…", () => { var d = new OpenFileDialog { Filter = "WAV 录音|*.wav" }; if (d.ShowDialog(this) == true) { _p.Pet.PurrSoundPath = d.FileName; wav.Text = Path.GetFileName(d.FileName); } }), With(wav, new(4, 7, 0, 0))), new(0, 6, 0, 0)));
    }
    private static T With<T>(T e, Thickness m) where T : FrameworkElement { e.Margin = m; return e; }

    private UIElement Reminders()
    {
        var list = new StackPanel();
        _commit.Add(() => { var b = _p.Reminders.Find(r => r.Enabled && r.ParsedTime is null); return b is null ? null : $"“{(b.Label == "" ? "未命名" : b.Label)}”还没有有效时间，请写成 12:00 这样。"; });
        void Fill()
        {
            list.Children.Clear();
            foreach (var r in _p.Reminders)
            {
                var days = new WrapPanel { Margin = new(0, 6, 0, 0) }; var cur = r.Days ?? _p.ReminderDefaults.Days;
                for (var d = 1; d <= 7; d++)
                {
                    var n = d; var c = new CheckBox { Content = "一二三四五六日"[d - 1].ToString(), IsChecked = cur.Contains(d), Style = Ui.Style("Chip") };
                    c.Click += (_, _) => { var s = (r.Days ?? _p.ReminderDefaults.Days).ToHashSet(); if (c.IsChecked == true) s.Add(n); else s.Remove(n); r.Days = [.. s.Order()]; }; days.Children.Add(c);
                }
                var top = Ui.Wrap(Box(r.Label, v => r.Label = v, 170), Box(r.Time ?? "", v => r.Time = v.Trim() == "" ? null : v.Trim().Replace('：', ':'), 70), Check("启用", r.Enabled, v => r.Enabled = v));
                var msg = Box(string.Join("\n", r.Messages), v => r.Messages = v.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim() != "").ToList(), 440, true);
                var row = Ui.Row(Ui.Button("预览", () => _c.PreviewReminder(r), "Ghost"), Ui.Button("删除", () => { _p.Reminders.Remove(r); Fill(); }, "Ghost"));
                var b = new Border { CornerRadius = new(10), Padding = new(13, 11, 13, 8), Margin = new(0, 0, 0, 10), Child = Ui.Col(top, msg, days, row) }; b.SetResourceReference(Border.BackgroundProperty, "Soft"); list.Children.Add(b);
            }
        }
        Fill();
        var def = _p.ReminderDefaults; string N(string v, int min, int max, Action<int> set) { if (int.TryParse(v, out var n) && n >= min && n <= max) set(n); return v; }
        return Page("提醒", Ui.Text("文案每行一句，按天轮换。小猫只按这里写的原文提醒。退出程序后提醒不会响。", style: "Dim", m: new(0, 0, 0, 10)), list,
            Ui.Row(Ui.Button("添加提醒", () => { _p.Reminders.Add(new() { Label = "新的提醒", Time = "16:00", Enabled = true, Messages = ["到时间啦。"] }); Fill(); })),
            With(Ui.Wrap(Field("稍后几分钟", Box(def.SnoozeMinutes + "", v => N(v, 1, 120, n => def.SnoozeMinutes = n), 80)), Field("错过多久就不再补（分钟）", Box(def.SkipAfterMinutes + "", v => N(v, 1, 240, n => def.SkipAfterMinutes = n), 80))), new(0, 14, 0, 0)));
    }

    private UIElement Keys()
    {
        UIElement Key(string name, Func<string> get, Action<string> set)
        {
            var b = new TextBox { Text = get(), Width = 200, IsReadOnly = true, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "点一下，然后按下新的组合键" };
            // 录键时先放开已注册的快捷键，否则按下去会直接触发截图。
            b.GotKeyboardFocus += (_, _) => { _c.SuspendHotkeys(); b.Text = "请按下组合键…"; }; b.LostKeyboardFocus += (_, _) => { b.Text = get(); _c.ApplyHotkeys(); };
            b.PreviewKeyDown += (_, e) =>
            {
                var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key; if (k == System.Windows.Input.Key.Tab) return; e.Handled = true; var m = Keyboard.Modifiers;
                if (k is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete) { set(""); b.Text = "（不使用）"; return; }
                var name = k is >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 ? ((char)('0' + (k - System.Windows.Input.Key.D0))).ToString() : k.ToString();
                var s = (m.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (m.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (m.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (m.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + name;
                if (Hotkey.TryParse(s, out var h)) { set(h.ToString()); b.Text = h.ToString(); }
            };
            return Field(name, b);
        }
        var k = _p.Shortcuts;
        _commit.Add(() => { var a = new[] { k.Capture, k.Translate, k.Meeting }.Where(x => x != "").ToList(); return a.Distinct().Count() == a.Count ? null : "有两个功能用了同一个快捷键，请改掉一个。"; });
        return Page("快捷键", Key("区域截图", () => k.Capture, v => k.Capture = v), Key("翻译选中的文字", () => k.Translate, v => k.Translate = v), Key("组会模式", () => k.Meeting, v => k.Meeting = v),
            Ui.Text("点一下输入框，按下新的组合键，再点“保存”。需要包含 Ctrl、Alt 或 Win。按 Backspace 表示不使用。", style: "Dim"));
    }

    private UIElement Translate()
    {
        var t = _p.Translation; var info = Ui.Text("", style: "Dim", m: new(0, 6, 0, 0)); var models = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left }; var on = Check("启用“在猫旁翻译”", t.LocalModelEnabled, v => t.LocalModelEnabled = v);
        if (t.LocalModel is { } cur) { models.Items.Add(cur); models.SelectedIndex = 0; }
        models.SelectionChanged += (_, _) => { if (models.SelectedItem is string s) t.LocalModel = s; };
        async void Test()
        {
            info.Text = "正在连接本机 Ollama…";
            try
            {
                using var c = new OllamaClient(t.OllamaPort); var l = await c.ListAsync(default); var keep = t.LocalModel; models.Items.Clear(); foreach (var m in l) models.Items.Add(m.Name);
                models.SelectedItem = l.Any(m => m.Name == keep) ? keep : null; if (models.SelectedItem is null) t.LocalModel = null;
                info.Text = l.Count == 0 ? "已连上，但本机还没有安装模型。本程序不会替你下载。" : $"已连上，本机有 {l.Count} 个模型。云端模型不会列出。选一个再保存。";
            }
            catch (LocalModelException e) { info.Text = e.Message; }
        }
        _commit.Add(() => t.LocalModelEnabled && string.IsNullOrWhiteSpace(t.LocalModel) ? "要启用本地翻译，请先测试连接并选一个模型。" : null);
        return Page("翻译", Field("默认模式", Pick([("论文", "paper"), ("软件", "software"), ("报错", "error")], t.DefaultMode, v => t.DefaultMode = v)),
            Check("整条命中术语时直接显示释义", t.LookupGlossaryFirst, v => t.LookupGlossaryFirst = v),
            With(Ui.Text("本机模型（可选）", 14), new(0, 16, 0, 4)), Ui.Text("需要你自己先装好 Ollama 和模型。原文只发给这台电脑上的 Ollama，不会联网。", style: "Dim", m: new(0, 0, 0, 8)), on,
            Field("模型", models), Ui.Row(Ui.Button("测试连接并刷新列表", Test)), info,
            With(Field("翻译后让模型在显存里停留", Pick([("立即释放（跑仿真时推荐）", 0), ("2 分钟", 2), ("10 分钟", 10)], t.KeepAliveMinutes, v => t.KeepAliveMinutes = v, 240)), new(0, 14, 0, 0)));
    }

    private UIElement Letters()
    {
        var host = new StackPanel();
        void Reveal()
        {
            host.Children.Clear(); var list = new StackPanel();
            void Fill() { list.Children.Clear(); for (var i = 0; i < _p.Letters.Count; i++) { var n = i; list.Children.Add(Field($"第 {n + 1} 张", Box(_p.Letters[n], v => _p.Letters[n] = v, 440, true))); list.Children.Add(With(Ui.Row(Ui.Button("删掉这张", () => { _p.Letters.RemoveAt(n); Fill(); }, "Ghost", new(-8, 0, 0, 0))), new(0, -10, 0, 10))); } }
            Fill(); host.Children.Add(Check("启用“拆小纸条”", _p.LettersEnabled, v => _p.LettersEnabled = v)); host.Children.Add(With(list, new(0, 10, 0, 0))); host.Children.Add(Ui.Row(Ui.Button("再写一张", () => { _p.Letters.Add(""); Fill(); })));
            if (_p.LetterExamples.Count > 0) host.Children.Add(Ui.Text("写法参考（只在这里显示，不会递给任何人）：\n" + string.Join("\n", _p.LetterExamples.Select(x => "· " + x)), style: "Dim", m: new(0, 16, 0, 0)));
        }
        host.Children.Add(Ui.Row(Ui.Button("我是写信的人，打开", Reveal)));
        return Page("小纸条", Ui.Text("这里存放预先写好的信。如果你是收信的人，建议别点开，让小猫递给你。", style: "Dim", m: new(0, 0, 0, 12)), host);
    }

    private UIElement Terms()
    {
        var list = new StackPanel(); var q = new TextBox { Width = 220 };
        void Fill()
        {
            list.Children.Clear(); var s = q.Text.Trim();
            foreach (var t in _terms.Where(t => s == "" || t.English.Contains(s, StringComparison.OrdinalIgnoreCase) || t.Chinese.Contains(s)).Take(60))
                list.Children.Add(Ui.Wrap(Box(t.English, v => { t.English = v; _termsDirty = true; }, 160), Box(t.Chinese, v => { t.Chinese = v; t.Mine = true; _termsDirty = true; }, 110), Box(t.Note, v => { t.Note = v; _termsDirty = true; }, 160), Ui.Button("×", () => { _terms.Remove(t); _termsDirty = true; Fill(); }, "Ghost")));
        }
        q.TextChanged += (_, _) => Fill(); Fill();
        void Import()
        {
            var d = new OpenFileDialog { Filter = "术语表 CSV|*.csv" }; if (d.ShowDialog(this) != true) return;
            try { var g = Glossary.Load(d.FileName); _terms.RemoveAll(t => g.Terms.Exists(x => x.English.Equals(t.English, StringComparison.OrdinalIgnoreCase) && x.Chinese == t.Chinese)); _terms.InsertRange(0, g.Terms); _termsDirty = true; Fill(); _status.Text = $"读入 {g.Terms.Count} 条，点“保存”生效。"; }
            catch (Exception e) when (e is IOException or FormatException) { _status.Text = "没能读入：第一行需要有 english 和 chinese 两列，编码为 UTF-8。"; }
        }
        return Page("术语表", Ui.Wrap(q, Ui.Button("添加", () => { q.Text = ""; _terms.Insert(0, new() { Mine = true }); Fill(); }), Ui.Button("导入 CSV…", Import)), Ui.Text("上面可以搜索。三列依次是英文、中文、说明。最多显示 60 条。", style: "Dim", m: new(0, 2, 0, 8)), list);
    }

    private UIElement Skins()
    {
        var m = _c.Pet; var report = Ui.Text("", style: "Dim", m: new(0, 8, 0, 0));
        void Describe(PetManifest x) { var (e, w) = x.Validate(); report.Text = (e.Count == 0 ? "" : "需要修正：\n" + string.Join("\n", e) + "\n") + (w.Count == 0 ? "动作齐全。" : "提醒：\n" + string.Join("\n", w.Take(30))); }
        Describe(m);
        var acts = new WrapPanel(); var names = new Dictionary<string, string> { ["idle"] = "趴着", ["blink"] = "眨眼", ["ear"] = "动耳朵", ["tail"] = "摆尾尖", ["lookUp"] = "抬头", ["petHead"] = "摸头", ["stretch"] = "伸懒腰", ["paw"] = "抬爪", ["sleep"] = "睡觉", ["lieDown"] = "侧躺", ["belly"] = "露肚子", ["bellyRub"] = "揉肚子", ["rollBack"] = "翻回来", ["watch"] = "盯球", ["crouch"] = "伏低", ["pounce"] = "扑球", ["carry"] = "叼信" };
        foreach (var a in PetManifest.KnownActions) acts.Children.Add(Ui.Button(names[a], () => _c.PreviewAction(a), null, new(0, 0, 6, 6)));
        acts.Children.Add(Ui.Button("回到平时", () => _c.PreviewAction("idle"), "Ghost"));
        var use = Ui.Text(Label(_p.Pet.SkinId), style: "Dim", m: new(0, 0, 0, 10)); string Label(string? id) => id is null ? $"正在使用：{m.Name}{(m.Prototype ? "（原型，不是真猫还原）" : "")}" : $"已选择：{id}，点“保存”生效";
        void Import()
        {
            var d = new OpenFolderDialog { Title = "选择含有 pet.json 的素材文件夹" }; if (d.ShowDialog(this) != true) return;
            try
            {
                var x = PetManifest.Load(d.FolderName); Describe(x); if (x.Validate().Errors.Count > 0) return;
                // 只复制清单里用到的帧，原片之类的其他文件不会被带进来。
                var id = $"{string.Concat(new DirectoryInfo(d.FolderName).Name.Split(Path.GetInvalidFileNameChars()))}-{DateTime.Now:MMddHHmmss}"; var to = Path.Combine(_c.Store.PetsDir, id); Directory.CreateDirectory(to);
                File.Copy(Path.Combine(d.FolderName, "pet.json"), Path.Combine(to, "pet.json"));
                foreach (var f in x.Actions.Values.SelectMany(a => a.Frames).Select(f => f.File).Distinct()) { var t = Path.Combine(to, f); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(Path.Combine(x.Dir, f), t); }
                _p.Pet.SkinId = id; use.Text = Label(id);
            }
            catch (Exception e) when (e is IOException or FormatException or System.Text.Json.JsonException or UnauthorizedAccessException) { Log.Error("pet-import", e); report.Text = "没能读入这个文件夹。请确认里面有 UTF-8 编码、格式正确的 pet.json。"; }
        }
        return Page("动作与素材", use, Ui.Row(Ui.Button("导入素材文件夹…", Import), Ui.Button("换回占位猫", () => { _p.Pet.SkinId = null; use.Text = "已换回占位猫，点“保存”生效"; }, "Ghost")), With(Ui.Text("动作预览", 14), new(0, 16, 0, 6)), acts, report);
    }

    private UIElement Data()
    {
        var wipe = new StackPanel();
        void Ask() { wipe.Children.Clear(); wipe.Children.Add(Ui.Text("会删除设置、便签、小纸条、提醒记录、术语修改和导入的素材，无法恢复，然后退出。", 13, m: new(0, 0, 0, 8))); wipe.Children.Add(Ui.Row(Ui.Button("全部删除并退出", () => _c.WipeAndExit(), "Primary"), Ui.Button("算了", Reset, "Ghost"))); }
        void Reset() { wipe.Children.Clear(); wipe.Children.Add(Ui.Row(Ui.Button("清空个人数据…", Ask))); }
        Reset();
        return Page("数据与测试", Ui.Text("所有内容只存在这台电脑的当前用户目录里。程序不做遥测；日志只记事件和错误类型，不写正文。", style: "Dim", m: new(0, 0, 0, 8)),
            Ui.Row(Ui.Button("打开数据文件夹", () => Process.Start(new ProcessStartInfo(_c.Store.Root) { UseShellExecute = true }))), With(wipe, new(0, 10, 0, 0)),
            With(Ui.Text("试一试", 14), new(0, 22, 0, 4)), Ui.Text("模拟明天早上第一次打开，看小猫递便签。期间的改动不会保存；从猫的右键菜单里结束。", style: "Dim", m: new(0, 0, 0, 8)), Ui.Row(Ui.Button("模拟次日", _c.SimulateNextDay), Ui.Button("结束模拟", _c.EndSimulation, "Ghost")),
            With(Ui.Text("关于", 14), new(0, 22, 0, 4)), Ui.Text($"小猫来接班 {typeof(App).Assembly.GetName().Version!.ToString(3)}。第三方组件与许可见程序目录里的“许可”文件夹。", style: "Dim"));
    }
}
