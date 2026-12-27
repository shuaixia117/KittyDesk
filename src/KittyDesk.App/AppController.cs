using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KittyDesk.App.Platform;
using KittyDesk.App.Services;
using KittyDesk.App.Views;
using KittyDesk.Core;
using Microsoft.Win32;

namespace KittyDesk.App;

/// <summary>把猫、提醒、便签、截图和翻译串起来。所有状态变化都经过这里。</summary>
internal sealed class AppController : IDisposable
{
    private readonly DataStore _store; private readonly MessageHost _host; private readonly SurfaceState _surface = new();
    private readonly ReminderEngine _reminders; private readonly NoteBook _notes; private readonly LetterBox _letters;
    private readonly PetWindow _pet; private readonly Bubble _bubble; private readonly DispatcherTimer _clock = new();
    private readonly List<Window> _floaters = []; private readonly List<Window> _hiddenByMeeting = [];
    private TimeSpan _offset; private Glossary _glossary; private BallPlay? _play; private CaptureSession? _capture;
    private SettingsWindow? _settings; private TranslateCard? _card; private DueReminder? _active; private bool _focus, _simulating, _letterFromCat; private readonly TimeSpan _realOffset;

    public Profile Profile { get; private set; }
    public DataStore Store => _store;
    public Glossary Glossary => _glossary;
    public DateTime Now => DateTime.Now + _offset;
    public bool Simulating => _simulating;
    public PetPack Pet => _pet.Pack;
    /// <summary>猫在屏幕上的位置，藏起来时为空。</summary>
    public PxRect? PetRect => _surface.PetVisible ? Native.Rect(_pet) : null;

    public AppController(string root, string instance, TimeSpan offset, bool quiet)
    {
        _realOffset = _offset = offset;
        _store = new(root, Path.Combine(AppContext.BaseDirectory, "config"));
        Profile = _store.LoadProfile(); _glossary = LoadGlossary();
        _reminders = new(_store.ReminderFile); _notes = new(_store.NoteFile); _letters = new(_store.LetterFile);
        Ui.ApplyTheme();

        _pet = new(LoadPet(Profile.Pet.SkinId), Profile.Pet.View); _bubble = new(_pet); _bubble.Shown += w => Track(w);
        _pet.Gestured += OnGesture; _pet.Moved += _bubble.Follow; _pet.DragStarted += () => _play?.Stop(false); _pet.DragEnded += OnDragEnded;
        _pet.MenuRequested += OpenMenu; _pet.ResizeRequested += d => { Profile.Pet.HeightDip = Math.Clamp(Profile.Pet.HeightDip + d, PetSettings.MinHeight, PetSettings.MaxHeight); ResizePet(); SaveProfile(); };

        _pet.ViewChanged += (v, turned) => Log.Info($"pet-view {v} {(turned ? "转身动画" : "直接切换")}");
        _pet.ViewMissing += v => { RememberView(); Say($"{PetPack.NameOf(v)}的素材打不开，先不转了。"); };

        _host = new(instance); _host.Command += Execute; _host.TrayMenu += OpenMenu; _host.TrayClick += () => Execute(AppCommand.Show);
        _host.DisplayChanged += OnDisplayChanged; _host.WorkAreaChanged += Reseat; _pet.ScaleChanged += Reseat; _host.SettingChanged += () => { Ui.ApplyTheme(); ApplyMood(); };
        using (var s = Application.GetResourceStream(new Uri("pack://application:,,,/kitty.ico")).Stream) { using var ms = new MemoryStream(); s.CopyTo(ms); _host.ShowTray(ms.ToArray(), Tip); }

        _surface.UserHidden = Profile.Pet.Hidden;
        ResizePet(); PlacePet(); ApplySurface();
        SystemEvents.PowerModeChanged += OnPower; SystemEvents.SessionSwitch += OnSession;
        Autostart.Set(Profile.Pet.StartWithWindows);   // 程序换过位置时顺带更新路径

        var bad = ApplyHotkeys();
        if (_store.IsFirstRun && !quiet) _pet.Dispatcher.BeginInvoke(() => Say(Profile.FirstMeeting, 14, new("好呀", () => _pet.Interact("petHead", false), true), new("看看设置", () => OpenSettings())), DispatcherPriority.ContextIdle);
        else if (bad.Count > 0) _pet.Dispatcher.BeginInvoke(() => HotkeyConflict(bad), DispatcherPriority.ContextIdle);

        _clock.Tick += (_, _) => OnClock(); ScheduleClock(); _pet.Dispatcher.BeginInvoke(OnClock, DispatcherPriority.ApplicationIdle);
        Log.Info("start " + typeof(AppController).Assembly.GetName().Version + " " + Environment.OSVersion.Version);
    }

    private string Tip => $"{Profile.CatName}{(_surface.Meeting ? "（组会模式）" : "")} · 小猫来接班";

    // ---------- 时间 ----------
    /// <summary>每分钟醒一次，对齐到整分。</summary>
    private void ScheduleClock() { _clock.Stop(); var n = Now; _clock.Interval = TimeSpan.FromMilliseconds(60_000 - n.Second * 1000 - n.Millisecond + 60); _clock.Start(); }

    private void OnClock()
    {
        ScheduleClock(); ApplyMood();
        // 正在看气泡、玩球或框选时先不打断；提醒在宽限时间内会等到下一次检查。
        if (_active is null || !_bubble.Open)
        {
            if (_reminders.Tick(Now, Profile, _surface.CanNotify) is { } due) { ShowReminder(due); return; }
        }
        // 早上的便签等她真的在电脑前再递。
        if (_notes.ShouldPrompt(Now, _surface.CanNotify && _surface.PetVisible) && !_bubble.Open && _play is null && Native.IdleTime() < TimeSpan.FromMinutes(1))
        {
            _notes.MarkPrompted(Now); _letterFromCat = true; ApplyMood();
            Say(Profile.MorningNote, 0, new("打开便签", OpenMorningNote, true), new("等会儿看", () => { }));
        }
    }

    private void OpenMorningNote() { _letterFromCat = false; ApplyMood(); _bubble.Close(); ShowNear(NoteViews.Read(_notes, Now, true)); }

    private void ShowReminder(DueReminder d)
    {
        _play?.Stop(); _active = d;
        var o = d.Occurrence; var min = Profile.ReminderDefaults.SnoozeMinutes; var goodnight = d.Reminder.Action == Reminder.GoodnightAction;
        var act = d.Reminder.Action switch { "stretch" or Reminder.GoodnightAction => "stretch", "paw" => "paw", _ => "lookUp" };
        _pet.EndBelly(); _pet.Interact(act, false);
        var tail = new[] { new BubbleButton($"稍后 {min} 分钟", () => _reminders.Snooze(o, Now, min)), new BubbleButton("今天跳过", () => _reminders.SkipToday(o)) };
        BubbleButton[] head = goodnight
            ? [new("留一句", () => { _reminders.Complete(o); WriteNote(); }, true), new("直接晚安", () => { _reminders.Complete(o); _pet.Interact("blink", false); })]
            : [new("已完成", () => { _reminders.Complete(o); _pet.Interact("blink", false); }, true)];
        // 没理它就自己收起来，记录仍是“提示过”，不会当成完成。
        _bubble.Show(Call(d.Message), 120, () => _active = null, [.. head, .. tail]);
    }

    private string Call(string s) => Profile.Nickname.Trim() == "" ? s : $"{Profile.Nickname.Trim()}，{s}";
    private void Say(string s, double sec = 7, params BubbleButton[] b) { if (_surface.CanNotify) _bubble.Show(s, sec, null, b); }

    // ---------- 显示与隐藏 ----------
    private Window Track(Window w) { _floaters.Add(w); w.Closed += (_, _) => { _floaters.Remove(w); _hiddenByMeeting.Remove(w); }; return w; }

    private void ApplySurface()
    {
        if (!_surface.PetVisible) _play?.Stop();
        if (_surface.PetVisible && !_pet.IsVisible) { _pet.Show(); PlacePet(); Native.SetWindowPos(Native.Handle(_pet), Native.HWND_TOPMOST, 0, 0, 0, 0, 0x13); ApplyMood(); }
        else if (!_surface.PetVisible && _pet.IsVisible) _pet.Hide();
        _host.SetTip(Tip);
    }

    private void SetMeeting(bool on)
    {
        if (_surface.Meeting == on) return; _surface.Meeting = on;
        if (on) { _bubble.Close(); foreach (var w in _floaters.Where(w => w.Tag is LetterView.PrivateTag).ToList()) w.Close(); foreach (var w in _floaters.Where(w => w.IsVisible).ToList()) { w.Hide(); _hiddenByMeeting.Add(w); } }
        else { foreach (var w in _hiddenByMeeting) w.Show(); _hiddenByMeeting.Clear(); _pet.Dispatcher.BeginInvoke(OnClock, DispatcherPriority.Background); }
        ApplySurface();
    }

    private void ToggleHidden() { _surface.UserHidden = Profile.Pet.Hidden = !_surface.UserHidden; SaveProfile(); if (_surface.UserHidden) _bubble.Close(); ApplySurface(); }

    private bool Reduced => Profile.Pet.ReducedMotion == "on" || Profile.Pet.ReducedMotion != "off" && !SystemParameters.ClientAreaAnimation;
    private void ApplyMood() => _pet.SetMood(_focus || Now.Hour >= 23 || Now.Hour < 6, Reduced, _letterFromCat);

    private void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) _pet.Dispatcher.BeginInvoke(OnClock, DispatcherPriority.Background); }
    private void OnSession(object s, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            _pet.Dispatcher.BeginInvoke(() => { _surface.Locked = e.Reason == SessionSwitchReason.SessionLock; if (!_surface.Locked) OnClock(); });
    }
    private void OnDisplayChanged() { _capture?.Cancel(); _play?.Stop(false); PlacePet(); _bubble.Follow(); foreach (var w in _floaters.ToList()) { var r = Native.Rect(w); if (ScreenMath.MonitorOf(r, Native.Monitors()) is { } m && m.Bounds.Overlap(r) == 0) { var c = ScreenMath.Clamp(r, m.Work); Native.Move(w, c.X, c.Y); } } }

    // ---------- 猫 ----------
    private PxRect PetSize() { var m = Native.Monitors(); var p = Profile.Pet.Placement; var s = (m.FirstOrDefault(x => x.Id == p?.Monitor) ?? m.FirstOrDefault(x => x.Primary) ?? m[0]).Scale; return new(0, 0, (int)(_pet.Width * s), (int)(_pet.Height * s)); }
    /// <summary>先按估计的大小放，窗口可见后再按实际大小校正一次：移到另一块屏幕时缩放可能跟着变。</summary>
    private void PlacePet()
    {
        var z = PetSize();
        for (var i = 0; i < 2; i++)
        {
            var r = ScreenMath.Restore(Profile.Pet.Placement, z.W, z.H, Native.Monitors(), _pet.Foot); Native.Move(_pet, r.X, r.Y);
            if (!_pet.IsVisible) return; _pet.UpdateLayout(); z = Native.Rect(_pet);
        }
    }
    /// <summary>任务栏或系统缩放变了：等窗口调整完再按脚底重新放。拖动和玩球途中不动，结束时自然会归位。</summary>
    private void Reseat() => _pet.Dispatcher.BeginInvoke(() => { if (_play is null && !_pet.Dragging) { PlacePet(); _bubble.Follow(); } }, DispatcherPriority.Background);

    /// <summary>改大小或换素材，脚底锚点不动。</summary>
    private void ResizePet(PetPack? next = null)
    {
        _play?.Stop(); var old = Native.Rect(_pet); var foot = _pet.Foot;
        if (next is not null) { _pet.SetPack(next, Profile.Pet.View); Profile.Pet.View = _pet.View == "" ? null : _pet.View; } _pet.Resize(Profile.Pet.HeightDip); if (!_pet.IsVisible) return;
        _pet.UpdateLayout(); var r = Native.Rect(_pet); var m = ScreenMath.MonitorOf(old, Native.Monitors()); if (m is null) return;
        r = ScreenMath.KeepFoot(old, foot, r.W, r.H, _pet.Foot, m); Native.Move(_pet, r.X, r.Y); RememberPlace(); _bubble.Follow();
    }
    private void OnDragEnded()
    {
        var ms = Native.Monitors(); var r = Native.Rect(_pet);
        if (ScreenMath.MonitorOf(r, ms) is { } m) { r = ScreenMath.Settle(r, m, _pet.Foot); Native.Move(_pet, r.X, r.Y); }
        RememberPlace(); SaveProfile(); _bubble.Follow();
    }
    private void RememberPlace() => Profile.Pet.Placement = ScreenMath.Remember(Native.Rect(_pet), Native.Monitors(), _pet.Foot);
    private void RememberView() { Profile.Pet.View = _pet.View == "" ? null : _pet.View; SaveProfile(); }

    private void OnGesture(Gesture g)
    {
        if (_play is not null) return;
        switch (g)
        {
            case Gesture.PetHead: if (_pet.Interact("petHead")) Purr(); break;
            case Gesture.RevealBelly: if (!_pet.BellyUp) _pet.RevealBelly(); else _pet.EndBelly(); break;
            case Gesture.RubBelly: if (_pet.Interact("bellyRub")) Purr(); break;
            case Gesture.PawTap: if (!_pet.BellyUp) _pet.Interact("paw"); break;
            case Gesture.TriplePaw: if (Profile.UsableLetters.Count > 0) OpenLetter(); else _pet.Interact("paw"); break;
            case Gesture.Tap: if (!_pet.BellyUp && !_letterFromCat) _pet.Interact("lookUp"); break;
            case Gesture.OpenNote: OpenMorningNote(); break;
        }
    }
    private void Purr() { if (Profile.Pet.SoundEnabled && Profile.Pet.PurrSoundPath is { } f && File.Exists(f)) Native.PlaySoundW(f, 0, 0x20000 | 0x1 | 0x2 | 0x10); }

    private void TogglePlay()
    {
        if (_play is not null) { _play.Stop(); return; }
        if (!_surface.PetVisible || Reduced || !_pet.CanPlayBall) return;
        _bubble.Close(); _pet.EndBelly(); _pet.FaceBall(() => { if (_play is not null) return; _play = new(_pet); _play.Ended += () => _play = null; _play.Start(); });
    }

    private void ShowNear(Window w)
    {
        Track(w); w.Show();
        Ui.PlaceWindow(w, Native.Rect(_pet), (a, ww, h, area, s) => ScreenMath.PlaceAbove(a, ww, h, area, (int)(-(_pet.HeadRoom + 4) * s)));
        Native.SetForegroundWindow(Native.Handle(w)); w.Activate();
    }
    private void WriteNote() => ShowNear(NoteViews.Write(_notes, () => Now, Profile.CatName, () => { _pet.Interact("blink", false); Say("收好啦，明天给你。", 5); }));
    private void ReadNotes() => ShowNear(NoteViews.Read(_notes, Now, false));
    private void OpenLetter() { if (_letters.Draw(Profile) is { } l) { _bubble.Close(); ShowNear(LetterView.Create(l, Profile.Nickname, Profile.Signature)); } }

    // ---------- 菜单 ----------
    private void OpenMenu()
    {
        if (_surface.Capturing) return;
        var m = new ContextMenu();
        void Add(string s, Action a, string key = "", bool check = false, bool on = true) { var i = new MenuItem { Header = s, InputGestureText = key, IsChecked = check, IsEnabled = on }; i.Click += (_, _) => m.Dispatcher.BeginInvoke(a, DispatcherPriority.Background); m.Items.Add(i); }
        void Sep() => m.Items.Add(new Separator());
        void Views()
        {
            var v = new MenuItem { Header = "朝向" };
            foreach (var d in PetPack.Directions) { var has = _pet.Pack.Views.ContainsKey(d); var i = new MenuItem { Header = PetPack.NameOf(d) + (has ? "" : "（还缺素材）"), IsEnabled = has, IsChecked = d == _pet.View, MinWidth = 96 }; i.Click += (_, _) => m.Dispatcher.BeginInvoke(() => { if (_pet.SelectView(d)) RememberView(); }, DispatcherPriority.Background); v.Items.Add(i); }
            m.Items.Add(v);
        }
        var k = Profile.Shortcuts;
        Add("截图", () => Execute(AppCommand.Capture), k.Capture); Add("翻译", OpenEmptyCard, k.Translate); Sep();
        if (!_surface.Meeting)
        {
            Add("留一张便签", WriteNote); if (_notes.All.Count > 0) Add("看看便签", ReadNotes);
            if (Profile.UsableLetters.Count > 0) Add("拆小纸条", OpenLetter);
            if (_surface.PetVisible) Add(_play is not null ? "收球" : _pet.CanPlayBall ? "玩球" : "玩球（还缺扑球动作）", TogglePlay, on: !Reduced && _pet.CanPlayBall || _play is not null);
            if (_surface.PetVisible && _pet.Pack.Multi) Views();
            var sleeps = _pet.Pack.Views[_pet.View].Has("sleep"); Add(sleeps ? "专注（小猫去睡）" : "专注（还缺睡觉动作）", () => { _focus = !_focus; ApplyMood(); }, check: _focus, on: sleeps || _focus); Sep();
        }
        Add("组会模式", () => SetMeeting(!_surface.Meeting), k.Meeting, _surface.Meeting);
        if (!_surface.Meeting) { Add(_surface.UserHidden ? "叫小猫回来" : "隐藏小猫", ToggleHidden); Add("提醒", () => OpenSettings(1)); }
        if (_simulating) Add("结束模拟次日", EndSimulation);
        Add("设置", () => OpenSettings()); Sep(); Add("完全退出（提醒也会停）", Exit);
        Ui.OpenMenu(m, _host.Handle);
    }

    public async void Execute(AppCommand c)
    {
        try
        {
            switch (c)
            {
                case AppCommand.Capture: await CaptureAsync(); break;
                case AppCommand.Translate: await TranslateSelectionAsync(); break;
                case AppCommand.Meeting: if (!_surface.Capturing) SetMeeting(!_surface.Meeting); break;
                case AppCommand.Settings: OpenSettings(); break;
                case AppCommand.Play: TogglePlay(); break;
                case AppCommand.Exit: Exit(); break;
                case AppCommand.Show: if (_surface.Meeting || _surface.Capturing) break; if (_surface.UserHidden) ToggleHidden(); PlacePet(); _pet.Interact("lookUp", false); break;
            }
        }
        catch (Exception e) { Log.Error("command " + c, e); Recover(); }
    }

    /// <summary>任何意外之后都保证猫和贴图能回来。</summary>
    public void Recover() { if (_surface.Capturing) _capture?.Cancel(); else ApplySurface(); }

    // ---------- 截图 ----------
    private async Task<CaptureResult?> GrabAsync(bool ocrOnly)
    {
        if (_surface.Capturing) return null;
        var prev = Native.GetForegroundWindow(); _surface.Capturing = true; _play?.Stop();
        var hidden = _floaters.Where(w => w.IsVisible).ToList();
        try
        {
            _pet.Hide(); foreach (var w in hidden) w.Hide();
            await _pet.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            await Task.Run(Native.WaitForCompositor); await Task.Delay(70);   // 等桌面真正重绘完
            _capture = CaptureSession.Begin(ocrOnly, !_surface.Meeting);
            return await _capture.Result;
        }
        finally
        {
            _capture = null; _surface.Capturing = false;
            foreach (var w in hidden) if (_floaters.Contains(w)) w.Show();
            ApplySurface(); if (prev != 0) Native.SetForegroundWindow(prev);
        }
    }

    private async Task CaptureAsync()
    {
        var r = await GrabAsync(false);
        switch (r?.Action)
        {
            case CaptureAction.Copy: await CopyImage(r.Image!); break;
            case CaptureAction.Pin: Track(new PinWindow(r.Image!, r.Area, b => _ = CopyImage(b), SaveImage)).Show(); break;
            case CaptureAction.Save: SaveImage(r.Image!); break;
            case CaptureAction.Ocr: await RecognizeAsync(r); break;
        }
    }
    private async Task CopyImage(BitmapSource b) { if (!await Clip.SetAsync(b)) Say("剪贴板正被别的程序占用，这张没有复制成功。"); }

    private void SaveImage(BitmapSource b)
    {
        var d = new SaveFileDialog { Filter = "PNG 图片|*.png", FileName = $"截图 {DateTime.Now:yyyy-MM-dd HHmmss}.png", AddExtension = true };
        if (d.ShowDialog() != true) return;
        try { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(d.FileName); e.Save(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("save-png", e); Say("没能存到那个位置，换个文件夹试试。"); }
    }

    // ---------- 翻译 ----------
    private TranslateCard Card()
    {
        if (_card is { Window.IsLoaded: true } && _card.Window.IsVisible) return _card;
        _card?.Window.Close();
        _card = new(new() { Profile = () => Profile, Glossary = () => _glossary, OpenSettings = () => OpenSettings(3), PickOcr = PickOcrAsync,
            Prefer = (en, zh) => { _glossary.Prefer(en, zh); SaveGlossary(); } });
        Track(_card.Window); return _card;
    }

    private void ShowCard(TranslateCard c, PxRect anchor)
    {
        c.Window.Topmost = true; if (c.Window.IsVisible) return;
        c.Window.Show(); Ui.PlaceWindow(c.Window, anchor, (a, w, h, area, s) => ScreenMath.PlaceNear(a, w, Math.Max(h, (int)(300 * s)), area, (int)(4 * s)));
    }
    private static PxRect AtCursor() { Native.GetCursorPos(out var p); return new(p.X, p.Y, 1, 1); }
    private void OpenEmptyCard() { var c = Card(); c.Set("", null); ShowCard(c, AtCursor()); }

    private async Task TranslateSelectionAsync()
    {
        if (_surface.Capturing) return;
        var at = AtCursor(); var r = await SelectionReader.ReadAsync();
        var c = Card();
        c.Set(r.Text, r.Status switch
        {
            SelectionStatus.Ok => null,
            SelectionStatus.Password => "这里是密码框，没有读取。",
            SelectionStatus.TimedOut => "前台程序正忙，没有读到选区。可以框选识字。",
            _ => "没有读到选中的文字。可以框选识字，或自己粘贴原文。"
        });
        ShowCard(c, at);
    }

    private async Task<string?> PickOcrAsync() { var r = await GrabAsync(true); return r?.Action == CaptureAction.Ocr ? await RecognizeAsync(r) : null; }

    private async Task<string?> RecognizeAsync(CaptureResult r)
    {
        var c = Card(); c.Set("", "正在本机识别…", r.Image); ShowCard(c, r.Area);
        try
        {
            var t = await Ocr.ReadAsync(r.Image!);
            if (t == "") { c.Set("", "没有认出文字。可以框大一点再试，或手动输入。", r.Image); return null; }
            c.Set(t, OcrHints.Caution(t) ?? "这是识别结果，可以直接改。", r.Image); return t;
        }
        catch (Exception e)
        {
            Log.Error("ocr", e is System.Reflection.TargetInvocationException { InnerException: { } i } ? i : e);
            c.Set("", "本机识别暂时用不了。可以手动输入，截图仍能复制和贴图。", r.Image); return null;
        }
    }

    // ---------- 设置 ----------
    public void OpenSettings(int tab = 0)
    {
        if (_settings is null) { _settings = new(this); _settings.Closed += (_, _) => { _settings = null; if (_card is not null) _card.Window.Topmost = true; }; Track(_settings); _settings.Show(); }
        if (_card is not null) _card.Window.Topmost = false; // 卡片先让开，文字还在
        _settings.SelectTab(tab); _settings.Activate();
    }

    /// <summary>返回没注册上的快捷键，设置页据此提示。</summary>
    public List<(AppCommand Cmd, string Key)> Apply(Profile p)
    {
        _reminders.OnRemindersEdited(Now, Profile, p);
        p.Pet.Placement = Profile.Pet.Placement; p.Pet.Hidden = Profile.Pet.Hidden; p.Pet.View = Profile.Pet.View;
        var skin = p.Pet.SkinId != Profile.Pet.SkinId; var size = p.Pet.HeightDip != Profile.Pet.HeightDip || skin;
        var pet = !skin ? null : p.Pet.SkinId is { } id ? TryLoadPet(SkinDir(id)) : LoadPet(null);
        if (skin && pet is null) { p.Pet.SkinId = Profile.Pet.SkinId; Say("新素材读不出来，先继续用现在的猫。", 8); }
        Profile = p; SaveProfile(); Autostart.Set(p.Pet.StartWithWindows);
        if (size) { ResizePet(pet); SaveProfile(); }
        ApplyMood(); _host.SetTip(Tip);
        return ApplyHotkeys();
    }
    public void SetGlossary(IEnumerable<Term> t) { _glossary.Replace(t); SaveGlossary(); }
    private void SaveGlossary() => _glossary.Save(_store.GlossaryPath);
    private void SaveProfile() => _store.ProfileFile.Write(Profile);
    public void SuspendHotkeys() => _host.ClearHotkeys();
    public List<(AppCommand Cmd, string Key)> ApplyHotkeys() => _host.SetHotkeys([(AppCommand.Capture, Profile.Shortcuts.Capture), (AppCommand.Translate, Profile.Shortcuts.Translate), (AppCommand.Meeting, Profile.Shortcuts.Meeting)]);
    private void HotkeyConflict(List<(AppCommand Cmd, string Key)> bad) => Say($"快捷键 {string.Join("、", bad.Select(b => b.Key))} 被别的程序占用了，换一个就好。", 20, new BubbleButton("去改键", () => OpenSettings(2), true));

    private Glossary LoadGlossary()
    {
        try { return Glossary.Load(_store.GlossaryPath); }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        { Log.Error("glossary", e); if (File.Exists(_store.GlossaryPath)) File.Copy(_store.GlossaryPath, _store.GlossaryPath + $".bad-{DateTime.Now:yyyyMMddHHmmss}", true); return Glossary.Parse(Glossary.BuiltInCsv); }
    }

    private static string BuiltInPet => Path.Combine(AppContext.BaseDirectory, "pets", "placeholder");
    public PetPack LoadPet(string? skin)
    {
        foreach (var dir in new[] { skin is null ? null : SkinDir(skin), Path.Combine(AppContext.BaseDirectory, "pets", "gift"), BuiltInPet })
        {
            if (dir is null) continue; if (TryLoadPet(dir) is { } m) return m;
            if (Directory.Exists(dir)) Log.Info("pet-load 上面这套素材没有启用，改用下一套");
        }
        throw new FileNotFoundException("pets/placeholder");
    }
    private string SkinDir(string id) => Path.Combine(_store.PetsDir, Path.GetFileName(id));
    /// <summary>清单有错或待机首帧打不开时返回空，由调用方换用别的素材。</summary>
    private static PetPack? TryLoadPet(string dir)
    {
        if (!File.Exists(Path.Combine(dir, "pet.json"))) return null;
        try
        {
            var m = PetPack.Load(dir); var why = PetImport.WhyUnusable(m); foreach (var l in m.Log) Log.Info("pet-load " + l);
            if (why is null) return m; Log.Info("pet-load 拒绝：" + why);
        }
        catch (Exception e) { Log.Info("pet-load 拒绝：" + PetImport.Explain(e)); Log.Error("pet-load", e); }
        return null;
    }
    public void PreviewAction(string a) { _play?.Stop(); _pet.EndBelly(); _pet.Preview(a); }
    public void PreviewReminder(Reminder r) { if (_surface.CanNotify) { _pet.Interact(r.Action == "stretch" || r.Action == Reminder.GoodnightAction ? "stretch" : r.Action, false); _bubble.Show(Call(r.Messages.FirstOrDefault(m => m.Trim() != "") ?? r.Label), 12, null, new BubbleButton("这是预览，不会记录", () => { })); } }

    // ---------- 模拟次日 ----------
    /// <summary>只在内存里把时间拨到明早，结束后丢弃期间的一切改动。</summary>
    public void SimulateNextDay()
    {
        if (_simulating) return; _simulating = true; _store.SuspendState(true);
        _offset = NoteBook.DayOf(Now).AddDays(1).ToDateTime(new(8, 59)) - DateTime.Now;
        if (_notes.All.Count == 0) _notes.Add("（示例）对比 A、B 两组出口温度", Now.AddDays(-1));
        _bubble.Close(); OnClock();
    }
    public void EndSimulation() { if (!_simulating) return; _simulating = false; _offset = _realOffset; _store.SuspendState(false); _notes.Reload(); _reminders.Reload(); _letterFromCat = false; _bubble.Close(); ApplyMood(); ScheduleClock(); Say("回到今天了，刚才的改动都没有保存。", 5); }

    public void WipeAndExit() { Autostart.Set(false); Dispose(); _store.WipePersonalData(); Application.Current.Shutdown(); }
    private void Exit() { Log.Info("exit"); Application.Current.Shutdown(); }

    private bool _disposed;
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        _clock.Stop(); _capture?.Cancel(); _play?.Stop(false); _bubble.Close();
        SystemEvents.PowerModeChanged -= OnPower; SystemEvents.SessionSwitch -= OnSession;
        foreach (var w in _floaters.ToList()) w.Close(); _pet.Close(); Native.PlaySoundW(null, 0, 0); _host.Dispose();
    }
}
