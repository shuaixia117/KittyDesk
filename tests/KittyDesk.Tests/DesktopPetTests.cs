namespace KittyDesk.Tests;

public class DesktopPetTests : TempDir
{
    private static readonly MonitorInfo Main = new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, true);
    private static readonly MonitorInfo LeftHi = new("B", new(-2880, -200, 2880, 1620), new(-2880, -200, 2880, 1560), 1.5, false);

    private static readonly Foot Full = new(.5, 1);

    [Fact] public void 截图恢复之前的状态()
    {
        var s = new SurfaceState(); s.Capturing = true; Assert.False(s.PetVisible || s.CanNotify); s.Capturing = false; Assert.True(s.PetVisible);
        s.Meeting = true; s.Capturing = true; s.Capturing = false; Assert.False(s.PetVisible || s.CanNotify); // 组会中取消截图后依旧隐藏
        s.Meeting = false; s.UserHidden = true; s.Capturing = true; s.Capturing = false; Assert.False(s.PetVisible); Assert.True(s.CanNotify);
    }
    [Fact] public void 选区换算_150缩放_反向拖_越界()
    {
        Assert.Equal(new PxRect(150, 300, 300, 150), ScreenMath.SelectionToPixels(300, 300, 100, 200, 1920, 1080, 2880, 1620));
        Assert.Equal(new PxRect(0, 0, 2880, 1620), ScreenMath.SelectionToPixels(-50, -50, 9999, 9999, 1920, 1080, 2880, 1620));
        Assert.Equal(new PxRect(10, 20, 30, 40), ScreenMath.SelectionToPixels(10, 20, 40, 60, 1920, 1080, 1920, 1080));
    }
    [Fact] public void 松手消息丢了_下一次移动就放开_排在后面的松手不算丢()
    {
        var w = new ReleaseWatch(); w.Down(true);
        Assert.False(w.Lost(true, true, 100, 100)); Assert.True(w.Lost(false, true, 110, 110));                      // 消息里已经说松开
        w.Down(true); Assert.False(w.Lost(true, false, 190, 200)); Assert.False(w.Lost(true, false, 200, 203));      // 松开之前的移动还在排队
        Assert.True(w.Lost(true, false, 216, 217));
        w.Down(true); Assert.False(w.Lost(true, false, 300, 301)); Assert.False(w.Lost(true, true, 310, 311)); Assert.False(w.Lost(true, false, 320, 321)); // 又按住了，重新算
        w.Down(false); Assert.False(w.Lost(true, false, 400, 400)); Assert.False(w.Lost(true, false, 500, 500));     // 系统从没说按着，只看消息
        w.Down(true); Assert.False(w.Lost(true, false, int.MaxValue - 5, int.MaxValue - 2)); Assert.True(w.Lost(true, false, int.MinValue + 20, int.MinValue + 21));
    }
    [Fact] public void 位置_负坐标屏记住_拔掉副屏回主屏()
    {
        var w = new PxRect(-2000, 500, 300, 210); var p = ScreenMath.Remember(w, [Main, LeftHi], Full); Assert.Equal("B", p.Monitor);
        Assert.Equal(w, ScreenMath.Restore(p, 300, 210, [Main, LeftHi], Full));
        var r = ScreenMath.Restore(p, 200, 140, [Main], Full); Assert.True(Main.Work.Overlap(r) == 200 * 140);
        Assert.Equal(new PxRect(-1500, 500, 300, 210), ScreenMath.Restore(p, 300, 210, [Main, LeftHi with { Bounds = new(-2380, -200, 2380, 1620), Work = new(-2380, -200, 2380, 1560) }], Full));
    }
    [Fact] public void 靠边吸附与卡片翻转()
    {
        Assert.Equal(1720, ScreenMath.Snap(new(1710, 500, 200, 140), Main.Work, 16).X);
        var c = ScreenMath.PlaceNear(new(1900, 1000, 0, 0), 400, 300, Main.Work, 12); Assert.Equal(new PxRect(1488, 688, 400, 300), c);
        Assert.True(Main.Work.Overlap(ScreenMath.PlaceAbove(new(1800, 0, 100, 100), 300, 120, Main.Work, 8)) == 36000);
        Assert.Equal("A", ScreenMath.MonitorOf(new(5000, 5000, 10, 10), [Main, LeftHi])!.Id);
    }

    [Fact]
    public void Settings_window_steps_aside_so_the_pet_does_not_cover_its_buttons()
    {
        PxRect area = new(0, 0, 1366, 720), win = new(145, 0, 1076, 720), pet = new(1090, 580, 260, 140);
        var r = ScreenMath.Aside(win, pet, area); Assert.Equal(new PxRect(14, 0, 1076, 720), r); Assert.Equal(0, r.Overlap(pet));   // 往左让，刚好不碰
        Assert.Equal(win, ScreenMath.Aside(win, default, area)); Assert.Equal(win, ScreenMath.Aside(win, new(0, 600, 100, 100), area)); // 猫藏着或不挡，不动
        Assert.Equal(270, ScreenMath.Aside(win, new(10, 580, 260, 140), area).X);                                                     // 猫在左边，往右让
        var big = ScreenMath.Aside(win, new(700, 300, 650, 420), area); Assert.Equal(0, big.X); Assert.True(area.Overlap(big) == (long)big.W * big.H); // 躲不开时挡得最少，也不出屏幕
        Assert.Equal(new PxRect(0, 0, 1500, 800), ScreenMath.Aside(new(-67, -40, 1500, 800), pet, area));                              // 比屏幕还大，保住左上角
    }
    [Theory, InlineData("Ctrl+Alt+S", true), InlineData("ctrl + shift + f5", true), InlineData("S", false), InlineData("Shift+S", false), InlineData("Ctrl+Alt", false), InlineData("Ctrl+A+B", false), InlineData("", false)]
    public void 快捷键解析(string s, bool ok) => Assert.Equal(ok, Hotkey.TryParse(s, out _));
    [Fact] public void 快捷键键值() { Hotkey.TryParse("Alt+Ctrl+F12", out var h); Assert.Equal((3u, 0x7Bu, "Ctrl+Alt+F12"), (h.Modifiers, h.VirtualKey, h.ToString())); }

    // ---- 手势 ----
    private static readonly Zones Z = new() { Head = new() { X = 0, Y = 0, W = 100, H = 100 }, Rear = new() { X = 200, Y = 50, W = 100, H = 100 }, Belly = new() { X = 100, Y = 60, W = 100, H = 80 }, Paw = new() { X = 60, Y = 110, W = 40, H = 30 }, Mouth = new() { X = 50, Y = 80 } };
    [Fact] public void 分区_肚子只在侧躺时有效()
    {
        Assert.Equal(Zone.Head, GestureRecognizer.Hit(Z, 50, 50, false, false)); Assert.Equal(Zone.Body, GestureRecognizer.Hit(Z, 150, 100, false, false));
        Assert.Equal(Zone.Belly, GestureRecognizer.Hit(Z, 150, 100, true, false)); Assert.Equal(Zone.Rear, GestureRecognizer.Hit(Z, 250, 100, false, false));
        Assert.Equal(Zone.Paw, GestureRecognizer.Hit(Z, 80, 125, false, false)); Assert.Equal(Zone.Mouth, GestureRecognizer.Hit(Z, 50, 80, false, true));
    }
    [Fact] public void 双击身体露肚子_单击不会()
    { var g = new GestureRecognizer(); g.Down(Zone.Rear, 0, 0); Assert.Equal(Gesture.Tap, g.Up(0)); g.Down(Zone.Body, 0, 0); Assert.Equal(Gesture.RevealBelly, g.Up(200)); g.Down(Zone.Rear, 0, 0); Assert.Equal(Gesture.Tap, g.Up(1000)); }
    [Fact] public void 拖动过阈值才算_且不触发双击()
    {
        var g = new GestureRecognizer(); g.Down(Zone.Rear, 0, 0); g.Up(0); g.Down(Zone.Rear, 0, 0);
        Assert.Equal(Gesture.None, g.Move(Zone.Rear, 3, 3, 10)); Assert.Equal(Gesture.Drag, g.Move(Zone.Rear, 8, 0, 20));
        Assert.Equal(Gesture.None, g.Up(100)); g.Down(Zone.Rear, 0, 0); Assert.Equal(Gesture.Tap, g.Up(200));
    }
    [Fact] public void 路过猫头不算摸_来回才算()
    {
        var g = new GestureRecognizer(); for (var i = 0; i < 20; i++) Assert.Equal(Gesture.None, g.Move(Zone.Head, i * 10, 50, i * 10));
        g = new(); var got = Gesture.None; for (var i = 0; i < 20 && got == Gesture.None; i++) got = g.Move(Zone.Head, 50 + 20 * (i % 2), 50, i * 40); Assert.Equal(Gesture.PetHead, got);
    }
    [Fact] public void 三连点猫爪()
    { var g = new GestureRecognizer(); Gesture Tap(double t) { g.Down(Zone.Paw, 0, 0); return g.Up(t); } Assert.Equal(Gesture.PawTap, Tap(0)); Tap(300); Assert.Equal(Gesture.TriplePaw, Tap(600)); Tap(5000); Tap(7000); Assert.Equal(Gesture.PawTap, Tap(9000)); }

    // ---- 球 ----
    private static Ball NewBall() => new() { X = 250, Y = 100, Left = 0, Right = 320, Top = 0, Floor = 220 };
    [Fact] public void 球有重力回弹减速_不出界()
    {
        var b = NewBall(); b.Vx = 900; b.Vy = -900; double peak1 = 0, peak2 = 0; var hits = 0; var py = b.Vy;
        for (var i = 0; i < 600; i++) { b.Step(i % 50 == 0 ? 0.5 : 0.033); Assert.InRange(b.X, 11, 309); Assert.InRange(b.Y, 11, 209.01); if (py > 0 && b.Vy < 0) hits++; if (hits == 1) peak1 = Math.Max(peak1, 220 - b.Y); if (hits == 2) peak2 = Math.Max(peak2, 220 - b.Y); py = b.Vy; }
        Assert.True(hits >= 2 && peak2 < peak1); Assert.True(b.Resting);
    }
    [Fact] public void 玩球流程_接触帧才改速度_会自己结束()
    {
        for (var seed = 0; seed < 30; seed++)
        {
            var b = NewBall(); var s = new PlaySession(b, 240, -1, new(seed)); s.Throw(); var order = new List<PlayPhase> { s.Phase }; var pounce = 0.0;
            for (var t = 0.0; t < 40 && s.Phase != PlayPhase.Done; t += 0.033)
            {
                s.Update(0.033); if (order[^1] != s.Phase) order.Add(s.Phase);
                if (s.Phase == PlayPhase.Pounce) { pounce += 0.033; if (pounce is > 0.2 and < 0.24) { var bats = s.Bats; if (s.Contact()) { Assert.Equal(bats + 1, s.Bats); Assert.True(b.Vx < 0); } } if (pounce > 0.5) { pounce = 0; s.PounceEnded(); } }
            }
            Assert.Equal(PlayPhase.Done, s.Phase); Assert.True(s.Bats > 0, $"seed {seed}");
            Assert.Equal([PlayPhase.Watch, PlayPhase.Crouch, PlayPhase.Pounce], order.Take(3));
        }
    }

    // ---- 素材清单 ----
    private PetManifest Load(string json, params string[] files)
    { File.WriteAllText(Path.Combine(Dir, "pet.json"), json); foreach (var f in files) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Dir, f))!); File.WriteAllText(Path.Combine(Dir, f), ""); } return PetManifest.Load(Dir); }
    [Fact] public void 缺帧退回待机()
    {
        var m = Load("""{"canvasWidth":480,"canvasHeight":360,"actions":{"idle":{"pattern":"idle/{n}.png","count":2},"petHead":{"frames":[{"file":"no.png"}]},"blink":{"frames":[{"file":"idle/000.png"}]}}}""", "idle/000.png");
        var (e, w) = m.Validate(); Assert.Empty(e); Assert.NotEmpty(w); Assert.Single(m.Actions["idle"].Frames);
        Assert.Equal("blink", m.Resolve("petHead")); Assert.Equal("idle", m.Resolve("pounce")); Assert.Equal("idle", m.Resolve("bellyRub"));
    }
    [Fact] public void 没有待机或路径越界要报错()
    { var m = Load("""{"canvasWidth":480,"canvasHeight":360,"actions":{"blink":{"frames":[{"file":"../../x.png"}]}}}"""); Assert.Equal(2, m.Validate().Errors.Count); }
}
